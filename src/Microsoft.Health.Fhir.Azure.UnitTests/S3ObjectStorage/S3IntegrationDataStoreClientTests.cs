// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Exceptions;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Azure.UnitTests.S3ObjectStorage
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.S3ObjectStorage)]
    public sealed class S3IntegrationDataStoreClientTests : IDisposable
    {
        private static readonly byte[] Patients = Encoding.UTF8.GetBytes(
            "{\"resourceType\":\"Patient\",\"id\":\"p1\"}\n{\"resourceType\":\"Patient\",\"id\":\"p2\",\"name\":[{\"family\":\"Müller\"}]}\n{\"resourceType\":\"Patient\",\"id\":\"p3\"}\n");

        private readonly S3TestStore _s3 = new S3TestStore();
        private readonly S3IntegrationDataStoreClient _client;

        public S3IntegrationDataStoreClientTests()
        {
            _s3.Handler.Put(S3TestStore.Bucket, "import/patients.ndjson", Patients);
            _s3.Handler.Put(S3TestStore.Bucket, "import/patients ü 2026+#1.ndjson", Patients);
            _s3.Handler.Put(S3TestStore.Bucket, "import/empty.ndjson", Array.Empty<byte>());

            _client = new S3IntegrationDataStoreClient(
                _s3.Store,
                Options.Create(new IntegrationDataStoreConfiguration { RetryInternalInSecondes = 0 }),
                NullLogger<S3IntegrationDataStoreClient>.Instance);
        }

        public void Dispose()
        {
            _s3.Dispose();
        }

        [Fact]
        public async Task GivenAnImportObject_WhenGettingProperties_ThenTheQuotedETagAndTheLengthAreReturnedFromMetadataOnly()
        {
            Dictionary<string, object> properties = await _client.GetPropertiesAsync(_s3.ObjectUri("import/patients.ndjson"), CancellationToken.None);

            Assert.Equal(new[] { "ETag", "Length" }, properties.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.Equal(InMemoryS3Handler.ETagOf(Patients), Assert.IsType<string>(properties["ETag"]));
            Assert.Equal((long)Patients.Length, Assert.IsType<long>(properties["Length"]));
            InMemoryS3Handler.RecordedRequest request = Assert.Single(_s3.Handler.Requests);
            Assert.Equal("HEAD", request.Method);
            Assert.Equal("import/patients.ndjson", request.Key);
            _s3.AssertSignedWithoutSecret();
        }

        [Fact]
        public async Task GivenAnImportObject_WhenDownloaded_ThenTheBytesAreReadWithRangedGets()
        {
            byte[] read = await ReadAllAsync(_client.DownloadResource(_s3.ObjectUri("import/patients.ndjson"), 0, CancellationToken.None));

            Assert.Equal(Patients, read);
            Assert.All(_s3.Handler.Requests.Where(r => r.Method == "GET"), r => Assert.NotNull(r.Range));
            Assert.Single(_s3.Handler.Requests, r => r.Method == "GET");
        }

        [Fact]
        public async Task GivenAStartOffset_WhenDownloaded_ThenTheStreamStartsThere()
        {
            int offset = Array.IndexOf(Patients, (byte)'\n') + 1;

            byte[] read = await ReadAllAsync(_client.DownloadResource(_s3.ObjectUri("import/patients.ndjson"), offset, CancellationToken.None));

            Assert.Equal(Patients.Skip(offset).ToArray(), read);
            Assert.Equal($"bytes={offset}-{Patients.Length - 1}", Assert.Single(_s3.Handler.Requests, r => r.Method == "GET").Range);
        }

        [Fact]
        public async Task GivenAnObjectLargerThanOneRange_WhenDownloaded_ThenRangesCoverItWithoutGapsOrOversizedReads()
        {
            byte[] large = Enumerable.Range(0, 1000).SelectMany(n => Encoding.UTF8.GetBytes($"{{\"resourceType\":\"Patient\",\"id\":\"gen-{n:D8}\"}}\n")).ToArray();
            _s3.Handler.Put(S3TestStore.Bucket, "import/large.ndjson", large);
            using var stream = new S3SourceStream(_s3.Store, "import/large.ndjson", 5, NullLogger.Instance) { BlockBufferSize = 4096 };

            byte[] read = await ReadAllAsync(stream);

            Assert.Equal(large.Skip(5).ToArray(), read);
            var ranges = _s3.Handler.Requests.Where(r => r.Method == "GET").Select(r => ParseRange(r.Range)).OrderBy(r => r.From).ToList();
            Assert.All(ranges, r => Assert.True(r.To - r.From + 1 <= 4096));
            Assert.Equal(5, ranges[0].From);
            Assert.Equal(large.Length - 1, ranges[^1].To);
            for (int i = 1; i < ranges.Count; i++)
            {
                Assert.Equal(ranges[i - 1].To + 1, ranges[i].From);
            }
        }

        [Fact]
        public async Task GivenAnEmptyObject_WhenReadAndInspected_ThenLengthIsZeroAndTheStreamIsEmpty()
        {
            Dictionary<string, object> properties = await _client.GetPropertiesAsync(_s3.ObjectUri("import/empty.ndjson"), CancellationToken.None);
            using Stream stream = _client.DownloadResource(_s3.ObjectUri("import/empty.ndjson"), 0, CancellationToken.None);

            Assert.Equal(0L, properties["Length"]);
            Assert.Equal("\"d41d8cd98f00b204e9800998ecf8427e\"", properties["ETag"]);
            Assert.Equal(0, stream.Read(new byte[16], 0, 16));
            Assert.DoesNotContain(_s3.Handler.Requests, r => r.Method == "GET");
        }

        [Fact]
        public async Task GivenAPercentEncodedUriWithSpecialCharacters_WhenRead_ThenTheExactKeyIsUsed()
        {
            Uri uri = new Uri($"{S3TestStore.Endpoint}/{S3TestStore.Bucket}/import/patients%20%C3%BC%202026%2B%231.ndjson");

            Dictionary<string, object> properties = await _client.GetPropertiesAsync(uri, CancellationToken.None);
            byte[] read = await ReadAllAsync(_client.DownloadResource(uri, 0, CancellationToken.None));

            Assert.Equal((long)Patients.Length, properties["Length"]);
            Assert.Equal(Patients, read);
            Assert.All(_s3.Handler.Requests, r => Assert.Equal("import/patients ü 2026+#1.ndjson", r.Key));
        }

        [Fact]
        public async Task GivenAMissingObject_WhenGettingProperties_ThenIntegrationDataStoreException404IsThrown()
        {
            IntegrationDataStoreException exception = await Assert.ThrowsAsync<IntegrationDataStoreException>(
                () => _client.GetPropertiesAsync(_s3.ObjectUri("import/missing.ndjson"), CancellationToken.None));

            Assert.Equal(HttpStatusCode.NotFound, exception.StatusCode);
            Assert.Single(_s3.Handler.Requests);
        }

        [Theory]
        [InlineData("https://baselinestorage.blob.core.windows.net/fhir/import/patients.ndjson")]
        [InlineData("https://seaweedfs.unit.test:8333/other.bucket/import/patients.ndjson")]
        public async Task GivenAUriOutsideTheStore_WhenGettingProperties_ThenIntegrationDataStoreException400IsThrownWithoutAnyRequest(string uri)
        {
            IntegrationDataStoreException exception = await Assert.ThrowsAsync<IntegrationDataStoreException>(
                () => _client.GetPropertiesAsync(new Uri(uri), CancellationToken.None));

            Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
            Assert.Empty(_s3.Handler.Requests);
            Assert.Throws<IntegrationDataStoreException>(() => _client.DownloadResource(new Uri(uri), 0, CancellationToken.None));
            Assert.Empty(_s3.Handler.Requests);
        }

        [Fact]
        public async Task GivenAccessIsDenied_WhenGettingProperties_ThenTheErrorIsAnInsufficientAccess403AsForBlob()
        {
            _s3.Handler.Interceptor = _ => InMemoryS3Handler.Error(HttpStatusCode.Forbidden, "AccessDenied");

            IntegrationDataStoreException exception = await Assert.ThrowsAsync<IntegrationDataStoreException>(
                () => _client.GetPropertiesAsync(_s3.ObjectUri("import/patients.ndjson"), CancellationToken.None));

            Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
            Assert.IsType<InsufficientAccessException>(exception.InnerException);
            Assert.Single(_s3.Handler.Requests);
        }

        [Fact]
        public async Task GivenAccessIsDenied_WhenGettingProperties_ThenTheRequestIsNotRetried()
        {
            int calls = 0;
            _s3.Handler.Interceptor = _ => Interlocked.Increment(ref calls) == 1 ? InMemoryS3Handler.Error(HttpStatusCode.Forbidden, "AccessDenied") : null;
            await Assert.ThrowsAsync<IntegrationDataStoreException>(() => _client.GetPropertiesAsync(_s3.ObjectUri("import/patients.ndjson"), CancellationToken.None));

            Assert.Equal(1, calls);
        }

        [Fact]
        public async Task GivenAServiceUnavailableResponseThenSuccess_WhenGettingProperties_ThenTheRequestIsRetried()
        {
            int calls = 0;
            _s3.Handler.Interceptor = _ => Interlocked.Increment(ref calls) == 1 ? InMemoryS3Handler.Error(HttpStatusCode.ServiceUnavailable, "SlowDown") : null;

            Dictionary<string, object> properties = await _client.GetPropertiesAsync(_s3.ObjectUri("import/patients.ndjson"), CancellationToken.None);

            Assert.Equal((long)Patients.Length, properties["Length"]);
            Assert.True(calls >= 2);
        }

        [Fact]
        public async Task GivenTheObjectDisappearsWhileReading_WhenDownloaded_ThenTheImportJobMessageForMovedFilesIsUsed()
        {
            using Stream stream = _client.DownloadResource(_s3.ObjectUri("import/patients.ndjson"), 0, CancellationToken.None);
            _s3.Handler.Interceptor = request => request.Method == "GET" ? InMemoryS3Handler.Error(HttpStatusCode.NotFound, "NoSuchKey") : null;

            IntegrationDataStoreException exception = await Assert.ThrowsAsync<IntegrationDataStoreException>(() => ReadAllAsync(stream, dispose: false));

            Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
            Assert.Equal("Input file deleted, renamed, or moved during job. Import processing operation failed.", exception.Message);
        }

        [Fact]
        public async Task GivenTheImportErrorStoreSequence_WhenRun_ThenTheErrorFileIsCommittedAppendedAndNoStagedBlockRemains()
        {
            Uri uri = await _client.PrepareResourceAsync("importerrors", "err-1.ndjson", CancellationToken.None);
            Assert.Equal($"{S3TestStore.Endpoint}/{S3TestStore.Bucket}/importerrors/err-1.ndjson", uri.AbsoluteUri);

            string b1 = Convert.ToBase64String(Encoding.UTF8.GetBytes("0001"));
            string b2 = Convert.ToBase64String(Encoding.UTF8.GetBytes("0002"));
            string b3 = Convert.ToBase64String(Encoding.UTF8.GetBytes("0003"));

            await _client.UploadBlockAsync(uri, new MemoryStream(Encoding.UTF8.GetBytes("A\n")), b1, CancellationToken.None);
            await _client.UploadBlockAsync(uri, new MemoryStream(Encoding.UTF8.GetBytes("B\n")), b2, CancellationToken.None);
            await _client.CommitAsync(uri, new[] { b1, b2 }, CancellationToken.None);
            Assert.Equal("A\nB\n", Encoding.UTF8.GetString(_s3.Handler.Get(S3TestStore.Bucket, "importerrors/err-1.ndjson")));

            await _client.UploadBlockAsync(uri, new MemoryStream(Encoding.UTF8.GetBytes("C\n")), b3, CancellationToken.None);
            await _client.AppendCommitAsync(uri, new[] { b3 }, CancellationToken.None);
            Assert.Equal("A\nB\nC\n", Encoding.UTF8.GetString(_s3.Handler.Get(S3TestStore.Bucket, "importerrors/err-1.ndjson")));

            string leaseId = await _client.TryAcquireLeaseAsync(uri, null, CancellationToken.None);
            Assert.False(string.IsNullOrEmpty(leaseId));
            await _client.TryReleaseLeaseAsync(uri, leaseId, CancellationToken.None);

            Assert.DoesNotContain(_s3.Handler.Keys(S3TestStore.Bucket), k => k.StartsWith(S3IntegrationDataStoreClient.StagedBlocksPrefix, StringComparison.Ordinal));
            Assert.Contains("importerrors/err-1.ndjson", _s3.Handler.Keys(S3TestStore.Bucket));
            _s3.AssertSignedWithoutSecret();
        }

        [Fact]
        public async Task GivenAppendToAnObjectThatDoesNotExistYet_WhenCommitted_ThenTheObjectHoldsTheNewBlocks()
        {
            Uri uri = await _client.PrepareResourceAsync("fhirlogs", "err-2.ndjson", CancellationToken.None);
            string block = Convert.ToBase64String(Guid.NewGuid().ToByteArray());

            await _client.UploadBlockAsync(uri, new MemoryStream(Encoding.UTF8.GetBytes("first error\n")), block, CancellationToken.None);
            await _client.AppendCommitAsync(uri, new[] { block }, CancellationToken.None);

            Assert.Equal("first error\n", Encoding.UTF8.GetString(_s3.Handler.Get(S3TestStore.Bucket, "fhirlogs/err-2.ndjson")));
        }

        [Fact]
        public async Task GivenManyStagedBlocks_WhenCommitted_ThenEveryListingPageIsReadAndAllStagedBlocksAreRemoved()
        {
            _s3.Handler.ListPageSize = 1;
            Uri uri = await _client.PrepareResourceAsync("importerrors", "err-3.ndjson", CancellationToken.None);
            string[] blocks = Enumerable.Range(1, 3).Select(i => Convert.ToBase64String(BitConverter.GetBytes(i))).ToArray();
            foreach (string block in blocks)
            {
                await _client.UploadBlockAsync(uri, new MemoryStream(Encoding.UTF8.GetBytes(block + "\n")), block, CancellationToken.None);
            }

            await _client.CommitAsync(uri, blocks, CancellationToken.None);

            Assert.Equal(string.Concat(blocks.Select(b => b + "\n")), Encoding.UTF8.GetString(_s3.Handler.Get(S3TestStore.Bucket, "importerrors/err-3.ndjson")));
            Assert.Equal(new[] { "importerrors/err-3.ndjson" }, _s3.Handler.Keys(S3TestStore.Bucket).Where(k => k.StartsWith("importerrors/", StringComparison.Ordinal) || k.StartsWith(".", StringComparison.Ordinal)));
            Assert.True(_s3.Handler.Requests.Count(r => r.Method == "GET" && r.Query.Contains("list-type=2", StringComparison.Ordinal)) >= 3);
        }

        [Fact]
        public async Task GivenAnUnknownBlockId_WhenCommitting_ThenIntegrationDataStoreException400IsThrownAndNothingIsWritten()
        {
            Uri uri = await _client.PrepareResourceAsync("importerrors", "err-4.ndjson", CancellationToken.None);

            IntegrationDataStoreException exception = await Assert.ThrowsAsync<IntegrationDataStoreException>(
                () => _client.CommitAsync(uri, new[] { "bm90LXN0YWdlZA==" }, CancellationToken.None));

            Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
            Assert.Null(_s3.Handler.Get(S3TestStore.Bucket, "importerrors/err-4.ndjson"));
        }

        [Theory]
        [InlineData("Bad_Name", "The specified resource name contains invalid characters.")]
        [InlineData("ab", "The specified resource name length is not within the permissible limits.")]
        public async Task GivenAnInvalidErrorContainerName_WhenPreparing_ThenTheMessageTheImportJobRecognizesIsUsed(string container, string message)
        {
            IntegrationDataStoreException exception = await Assert.ThrowsAsync<IntegrationDataStoreException>(
                () => _client.PrepareResourceAsync(container, "err.ndjson", CancellationToken.None));

            Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
            Assert.Equal(message, exception.Message);
            Assert.Empty(_s3.Handler.Requests);
        }

        [Fact]
        public async Task GivenTheStoreIsUnreachable_WhenPreparing_ThenIntegrationDataStoreException503IsThrownWithoutTheEndpoint()
        {
            _s3.Handler.Interceptor = _ => throw new HttpRequestException("connection refused (synthetic) seaweedfs.unit.test");
            var client = new S3IntegrationDataStoreClient(
                _s3.Store,
                Options.Create(new IntegrationDataStoreConfiguration { MaxRetryCount = 0 }),
                NullLogger<S3IntegrationDataStoreClient>.Instance);

            IntegrationDataStoreException exception = await Assert.ThrowsAsync<IntegrationDataStoreException>(
                () => client.PrepareResourceAsync("importerrors", "err.ndjson", CancellationToken.None));

            Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
            Assert.DoesNotContain("seaweedfs.unit.test", exception.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task GivenTheInMemoryTestSource_WhenUsed_ThenTheStoreIsNotContacted()
        {
            var uri = new Uri("inmemorytest://representative-import-1000");

            Dictionary<string, object> properties = await _client.GetPropertiesAsync(uri, CancellationToken.None);
            using Stream stream = _client.DownloadResource(uri, 0, CancellationToken.None);
            string lease = await _client.TryAcquireLeaseAsync(uri, "x", CancellationToken.None);

            Assert.True((long)properties["Length"] > 0);
            Assert.True(stream.ReadByte() >= 0);
            Assert.Equal("in-memory-test-source-lease", lease);
            Assert.Empty(_s3.Handler.Requests);
        }

        private static async Task<byte[]> ReadAllAsync(Stream stream, bool dispose = true)
        {
            try
            {
                using var buffer = new MemoryStream();
                byte[] chunk = new byte[1000];
                int read;
                while ((read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length))) > 0)
                {
                    buffer.Write(chunk, 0, read);
                }

                return buffer.ToArray();
            }
            finally
            {
                if (dispose)
                {
                    await stream.DisposeAsync();
                }
            }
        }

        private static (long From, long To) ParseRange(string range)
        {
            string[] parts = range["bytes=".Length..].Split('-');
            return (long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
