// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Azure.UnitTests.S3ObjectStorage
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.S3ObjectStorage)]
    public sealed class S3ObjectStoreTests : IDisposable
    {
        private readonly S3TestStore _s3 = new S3TestStore();

        public void Dispose()
        {
            _s3.Dispose();
        }

        [Fact]
        public void GivenTheStoreSettings_WhenTheClientIsCreated_ThenItUsesPathStyleSigV4AtTheConfiguredEndpointOnly()
        {
            using IAmazonS3 client = S3ObjectStore.CreateClient(_s3.Options);

            var config = Assert.IsType<AmazonS3Config>(client.Config);
            Assert.True(config.ForcePathStyle);
            Assert.Equal("us-east-1", config.AuthenticationRegion);
            Assert.Equal(new Uri(S3TestStore.Endpoint), new Uri(config.ServiceURL));
            Assert.True(config.IgnoreConfiguredEndpointUrls);
            Assert.Equal(RequestChecksumCalculation.WHEN_REQUIRED, config.RequestChecksumCalculation);
            Assert.Equal(ResponseChecksumValidation.WHEN_REQUIRED, config.ResponseChecksumValidation);
            Assert.Null(config.HttpClientFactory);
        }

        [Theory]
        [InlineData("exportbaseline/Patient-1.ndjson", "exportbaseline/Patient-1.ndjson")]
        [InlineData("exportbaseline/Patient ü+#1.ndjson", "exportbaseline/Patient%20%C3%BC%2B%231.ndjson")]
        [InlineData("import/patients ü 2026+#1.ndjson", "import/patients%20%C3%BC%202026%2B%231.ndjson")]
        [InlineData("a/2026-01-01T00:00:00-id/Patient-1.ndjson", "a/2026-01-01T00%3A00%3A00-id/Patient-1.ndjson")]
        public void GivenAKey_WhenItsUriIsBuilt_ThenTheUriIsPathStyleAndResolvesToTheSameKey(string key, string escapedKey)
        {
            Uri uri = _s3.Store.GetObjectUri(key);

            Assert.Equal($"{S3TestStore.Endpoint}/{S3TestStore.Bucket}/{escapedKey}", uri.AbsoluteUri);
            Assert.Equal($"/{S3TestStore.Bucket}/{key}", Uri.UnescapeDataString(uri.AbsolutePath));
            Assert.True(_s3.Store.TryGetObjectKey(uri, out string resolved));
            Assert.Equal(key, resolved);
        }

        [Theory]
        [InlineData("https://baselinestorage.blob.core.windows.net/fhir/import/patients.ndjson")]
        [InlineData("https://seaweedfs.unit.test:9000/fhir.exports/import/patients.ndjson")]
        [InlineData("http://seaweedfs.unit.test:8333/fhir.exports/import/patients.ndjson")]
        [InlineData("https://seaweedfs.unit.test:8333/other.bucket/import/patients.ndjson")]
        [InlineData("https://seaweedfs.unit.test:8333/fhir.exports/")]
        public void GivenAUriOutsideTheStoreBucket_WhenResolvingTheKey_ThenItIsRefused(string uri)
        {
            Assert.False(_s3.Store.TryGetObjectKey(new Uri(uri), out string key));
            Assert.Null(key);
        }

        [Theory]
        [InlineData("import/patients.ndjson", true)]
        [InlineData("import/../patients.ndjson", false)]
        [InlineData("./patients.ndjson", false)]
        [InlineData("", false)]
        public void GivenAKey_WhenValidated_ThenDotSegmentsThatUrisWouldNormalizeAreRefused(string key, bool valid)
        {
            Assert.Equal(valid, S3ObjectStore.IsValidObjectKey(key));
        }

        [Theory]
        [InlineData("exportbaseline", null)]
        [InlineData("0f3c2a6e-4c1b-4a8e-9f1d-2b7e5c9a1d34", null)]
        [InlineData("ab", "The specified resource name length is not within the permissible limits.")]
        [InlineData("Upper", "The specified resource name contains invalid characters.")]
        [InlineData("double--hyphen", "The specified resource name contains invalid characters.")]
        [InlineData("trailing-", "The specified resource name contains invalid characters.")]
        [InlineData("dot.name", "The specified resource name contains invalid characters.")]
        public void GivenAContainerName_WhenValidated_ThenTheAzureBlobRulesApply(string name, string expectedError)
        {
            Assert.Equal(expectedError, S3ObjectStore.GetContainerNameError(name));
        }

        [Fact]
        public async Task GivenTheBucketExists_WhenEnsuringIt_ThenOnlyAHeadRequestIsSent()
        {
            await _s3.Store.EnsureBucketAsync(CancellationToken.None);

            InMemoryS3Handler.RecordedRequest request = Assert.Single(_s3.Handler.Requests);
            Assert.Equal("HEAD", request.Method);
            Assert.Equal($"/{S3TestStore.Bucket}", request.Uri.AbsolutePath.TrimEnd('/'));
            _s3.AssertSignedWithoutSecret();
        }

        [Fact]
        public async Task GivenTheBucketIsMissing_WhenEnsuringIt_ThenItIsCreated()
        {
            using var s3 = new S3TestStore(createBucket: false);

            await s3.Store.EnsureBucketAsync(CancellationToken.None);

            Assert.True(s3.Handler.BucketExists(S3TestStore.Bucket));
            Assert.Equal(new[] { "HEAD", "PUT" }, s3.Handler.Requests.Select(r => r.Method));
        }

        [Fact]
        public async Task GivenTheBucketIsCreatedConcurrently_WhenEnsuringIt_ThenBucketAlreadyOwnedByYouIsIgnored()
        {
            _s3.Handler.Interceptor = request => request.Method == "HEAD"
                ? new System.Net.Http.HttpResponseMessage(HttpStatusCode.NotFound) { Content = new System.Net.Http.ByteArrayContent(Array.Empty<byte>()) }
                : null;

            await _s3.Store.EnsureBucketAsync(CancellationToken.None);

            Assert.Equal(new[] { "HEAD", "PUT" }, _s3.Handler.Requests.Select(r => r.Method));
        }

        [Fact]
        public async Task GivenAccessIsDenied_WhenEnsuringTheBucket_ThenTheErrorIsPassedToTheCaller()
        {
            _s3.Handler.Interceptor = _ => InMemoryS3Handler.Error(HttpStatusCode.Forbidden, "AccessDenied");

            AmazonS3Exception exception = await Assert.ThrowsAsync<AmazonS3Exception>(() => _s3.Store.EnsureBucketAsync(CancellationToken.None));

            Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
            Assert.True(S3ObjectStore.TryGetServiceStatusCode(exception, out HttpStatusCode status));
            Assert.Equal(HttpStatusCode.Forbidden, status);
            Assert.False(S3ObjectStore.IsTransient(exception, CancellationToken.None));
        }

        [Fact]
        public void GivenFailures_WhenClassified_ThenTransportAndServerErrorsAreTransientAndCancellationIsNot()
        {
            Assert.True(S3ObjectStore.IsTransportFailure(new System.Net.Http.HttpRequestException("x"), CancellationToken.None));
            Assert.True(S3ObjectStore.IsTransient(new AmazonS3Exception("x", ErrorType.Receiver, "InternalError", "r", HttpStatusCode.ServiceUnavailable), CancellationToken.None));
            Assert.False(S3ObjectStore.IsTransient(new AmazonS3Exception("x", ErrorType.Sender, "NoSuchKey", "r", HttpStatusCode.NotFound), CancellationToken.None));

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.False(S3ObjectStore.IsTransportFailure(new OperationCanceledException(), cancelled.Token));
            Assert.True(S3ObjectStore.IsTransportFailure(new TaskCanceledException(), CancellationToken.None));
        }
    }
}
