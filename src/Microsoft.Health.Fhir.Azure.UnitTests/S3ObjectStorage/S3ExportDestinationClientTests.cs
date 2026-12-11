// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.ExportDestinationClient;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Azure.UnitTests.S3ObjectStorage
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.S3ObjectStorage)]
    public sealed class S3ExportDestinationClientTests : IDisposable
    {
        private static readonly string[] Lines =
        {
            "{\"resourceType\":\"Patient\",\"id\":\"azlocal-patient-001\",\"meta\":{\"versionId\":\"1\"}}",
            "{\"resourceType\":\"Patient\",\"id\":\"azlocal-patient-002\",\"meta\":{\"versionId\":\"1\"},\"name\":[{\"family\":\"Müller-Ñúñez 李\"}]}",
            "{\"resourceType\":\"Patient\",\"id\":\"azlocal-patient-003\",\"meta\":{\"versionId\":\"2\"}}",
        };

        private readonly S3TestStore _s3 = new S3TestStore();
        private readonly S3ExportDestinationClient _client;

        public S3ExportDestinationClientTests()
        {
            _client = new S3ExportDestinationClient(_s3.Store, NullLogger<S3ExportDestinationClient>.Instance);
        }

        public void Dispose()
        {
            _client.Dispose();
            _s3.Dispose();
        }

        [Fact]
        public async Task GivenLines_WhenWrittenAndCommitted_ThenOneObjectHoldsTheBytesTheBlobWriterProduces()
        {
            await _client.ConnectAsync(CancellationToken.None, "exportbaseline");
            foreach (string line in Lines)
            {
                _client.WriteFilePart("Patient-1.ndjson", line);
            }

            IDictionary<string, Uri> committed = _client.Commit();

            KeyValuePair<string, Uri> entry = Assert.Single(committed);
            Assert.Equal("Patient-1.ndjson", entry.Key);
            Assert.Equal($"{S3TestStore.Endpoint}/{S3TestStore.Bucket}/exportbaseline/Patient-1.ndjson", entry.Value.AbsoluteUri);
            Assert.Equal(new[] { "exportbaseline/Patient-1.ndjson" }, _s3.Handler.Keys(S3TestStore.Bucket));
            Assert.Equal(ExpectedBytes(Lines), _s3.Handler.Get(S3TestStore.Bucket, "exportbaseline/Patient-1.ndjson"));
            Assert.Equal(new[] { "HEAD", "PUT" }, _s3.Handler.Requests.Select(r => r.Method));
            _s3.AssertSignedWithoutSecret();
        }

        [Fact]
        public async Task GivenAFileLargerThanOnePart_WhenCommitted_ThenItIsUploadedInPartsIntactWithNoUploadLeft()
        {
            await _client.ConnectAsync(CancellationToken.None, "exportlarge");
            var written = new MemoryStream();
            using (var expected = new StreamWriter(written, leaveOpen: true))
            {
                for (int n = 0; written.Length + 1024 < 12 * 1024 * 1024 || n == 0; n++)
                {
                    string line = string.Format(CultureInfo.InvariantCulture, "{{\"resourceType\":\"Observation\",\"id\":\"obs-{0:D8}\",\"status\":\"final\"}}", n);
                    _client.WriteFilePart("Observation-1.ndjson", line);
                    expected.WriteLine(line);
                    expected.Flush();
                }
            }

            Uri uri = _client.CommitFile("Observation-1.ndjson");

            Assert.Equal($"{S3TestStore.Endpoint}/{S3TestStore.Bucket}/exportlarge/Observation-1.ndjson", uri.AbsoluteUri);
            byte[] stored = _s3.Handler.Get(S3TestStore.Bucket, "exportlarge/Observation-1.ndjson");
            Assert.Equal(written.Length, stored.Length);
            Assert.Equal(SHA256.HashData(written.ToArray()), SHA256.HashData(stored));
            Assert.Equal(0, _s3.Handler.PendingMultipartUploads);
            Assert.Equal(2, _s3.Handler.Requests.Count(r => r.Method == "PUT" && r.Query.Contains("partNumber", StringComparison.Ordinal)));
            Assert.DoesNotContain(_s3.Handler.Requests, r => r.Method == "PUT" && !r.Query.Contains("partNumber", StringComparison.Ordinal));
            _s3.AssertSignedWithoutSecret();
        }

        [Fact]
        public async Task GivenAFileNameWithSpecialCharacters_WhenCommitted_ThenTheExactKeyAndAnEncodedUriAreUsed()
        {
            await _client.ConnectAsync(CancellationToken.None, "exportbaseline");
            _client.WriteFilePart("Patient ü+#1.ndjson", Lines[0]);

            Uri uri = Assert.Single(_client.Commit()).Value;

            Assert.Equal($"/{S3TestStore.Bucket}/exportbaseline/Patient ü+#1.ndjson", Uri.UnescapeDataString(uri.AbsolutePath));
            Assert.Empty(uri.Fragment);
            Assert.Equal(new[] { "exportbaseline/Patient ü+#1.ndjson" }, _s3.Handler.Keys(S3TestStore.Bucket));
            Assert.Equal(ExpectedBytes(Lines[0]), _s3.Handler.Get(S3TestStore.Bucket, "exportbaseline/Patient ü+#1.ndjson"));
        }

        [Fact]
        public async Task GivenAnExistingObject_WhenTheSameFileIsCommittedAgain_ThenItIsOverwritten()
        {
            _s3.Handler.Put(S3TestStore.Bucket, "exportbaseline/Patient-1.ndjson", Encoding.UTF8.GetBytes("old content that is longer than the new one\n"));
            await _client.ConnectAsync(CancellationToken.None, "exportbaseline");
            _client.WriteFilePart("Patient-1.ndjson", Lines[2]);

            _client.CommitFile("Patient-1.ndjson");

            Assert.Equal(ExpectedBytes(Lines[2]), _s3.Handler.Get(S3TestStore.Bucket, "exportbaseline/Patient-1.ndjson"));
        }

        [Fact]
        public async Task GivenTheBucketIsMissing_WhenConnecting_ThenItIsCreatedOnce()
        {
            using var s3 = new S3TestStore(createBucket: false);
            using var client = new S3ExportDestinationClient(s3.Store, NullLogger<S3ExportDestinationClient>.Instance);

            await client.ConnectAsync(CancellationToken.None, "exportbaseline");

            Assert.True(s3.Handler.BucketExists(S3TestStore.Bucket));
            Assert.Equal(new[] { "HEAD", "PUT" }, s3.Handler.Requests.Select(r => r.Method));
        }

        [Fact]
        public void GivenTheClientIsNotConnected_WhenWriting_ThenTheBlobClientMessageAnd500AreReturned()
        {
            DestinationConnectionException exception = Assert.Throws<DestinationConnectionException>(() => _client.WriteFilePart("Patient-1.ndjson", Lines[0]));

            Assert.Equal(HttpStatusCode.InternalServerError, exception.StatusCode);
            Assert.Equal("The destination client is not connected to the destination end point.", exception.Message);
            Assert.Empty(_s3.Handler.Requests);
        }

        [Fact]
        public async Task GivenAccessIsDeniedOnWrite_WhenCommitting_ThenDestinationConnectionException403IsThrownAndNothingIsStored()
        {
            _s3.Handler.Interceptor = request => request.Method is "PUT" or "POST" && request.Key.StartsWith("exportfail/", StringComparison.Ordinal)
                ? InMemoryS3Handler.Error(HttpStatusCode.Forbidden, "AccessDenied", "Access Denied (synthetic)")
                : null;
            await _client.ConnectAsync(CancellationToken.None, "exportfail");
            _client.WriteFilePart("Patient-1.ndjson", Lines[0]);

            DestinationConnectionException exception = Assert.Throws<DestinationConnectionException>(() => _client.Commit());

            Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
            Assert.DoesNotContain(_s3.SecretAccessKey, exception.ToString(), StringComparison.Ordinal);
            Assert.Empty(_s3.Handler.Keys(S3TestStore.Bucket));
            Assert.Empty(_client.Commit());
        }

        [Fact]
        public async Task GivenTheStoreIsUnreachable_WhenConnecting_ThenDestinationConnectionException503IsThrownWithoutTheEndpoint()
        {
            _s3.Handler.Interceptor = _ => throw new HttpRequestException("connection refused (synthetic) seaweedfs.unit.test:8333");

            DestinationConnectionException exception = await Assert.ThrowsAsync<DestinationConnectionException>(() => _client.ConnectAsync(CancellationToken.None, "exportbaseline"));

            Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
            Assert.DoesNotContain("seaweedfs.unit.test", exception.Message, StringComparison.Ordinal);
            Assert.All(_s3.Handler.Requests, r => Assert.Equal(S3TestStore.Host, r.Uri.Host));
            Assert.Throws<DestinationConnectionException>(() => _client.WriteFilePart("Patient-1.ndjson", Lines[0]));
        }

        [Theory]
        [InlineData("ab", "The specified resource name length is not within the permissible limits.")]
        [InlineData("Bad_Container", "The specified resource name contains invalid characters.")]
        public async Task GivenAnInvalidContainerName_WhenConnecting_ThenTheBlobNamingRulesApplyWith400(string container, string message)
        {
            DestinationConnectionException exception = await Assert.ThrowsAsync<DestinationConnectionException>(() => _client.ConnectAsync(CancellationToken.None, container));

            Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
            Assert.Equal(message, exception.Message);
            Assert.Empty(_s3.Handler.Requests);
        }

        [Fact]
        public async Task GivenAJobCreatedForAnAzureStorageAccount_WhenConnecting_ThenItIsRefusedWithoutContactingAnyStore()
        {
            var configuration = new ExportJobConfiguration { StorageAccountUri = "https://baselinestorage.blob.core.windows.net" };

            DestinationConnectionException exception = await Assert.ThrowsAsync<DestinationConnectionException>(() => _client.ConnectAsync(configuration, CancellationToken.None, "exportbaseline"));

            Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
            Assert.DoesNotContain("baselinestorage", exception.Message, StringComparison.Ordinal);
            Assert.Empty(_s3.Handler.Requests);
        }

        [Fact]
        public async Task GivenTheServerExportConfiguration_WhenConnecting_ThenTheStoreIsUsed()
        {
            await _client.ConnectAsync(new ExportJobConfiguration(), CancellationToken.None, "exportbaseline");
            _client.WriteFilePart("Patient-1.ndjson", Lines[0]);

            Assert.Single(_client.Commit());
        }

        [Fact]
        public async Task GivenAFileThatWasNotWritten_WhenCommitting_ThenArgumentExceptionIsThrownAsByTheBlobClient()
        {
            await _client.ConnectAsync(CancellationToken.None, "exportbaseline");

            Assert.Throws<ArgumentException>(() => _client.CommitFile("missing.ndjson"));
        }

        [Fact]
        public async Task GivenALargeFileThatIsNeverCommitted_WhenTheClientIsDisposed_ThenTheMultipartUploadIsAborted()
        {
            await _client.ConnectAsync(CancellationToken.None, "exportbaseline");
            string line = new string('x', 1024 * 1024);
            for (int i = 0; i < 9; i++)
            {
                _client.WriteFilePart("Big-1.ndjson", line);
            }

            Assert.Equal(1, _s3.Handler.PendingMultipartUploads);

            _client.Dispose();

            Assert.Equal(0, _s3.Handler.PendingMultipartUploads);
            Assert.Empty(_s3.Handler.Keys(S3TestStore.Bucket));
        }

        private static byte[] ExpectedBytes(params string[] lines)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(string.Concat(lines.Select(l => l + Environment.NewLine)));
        }
    }
}
