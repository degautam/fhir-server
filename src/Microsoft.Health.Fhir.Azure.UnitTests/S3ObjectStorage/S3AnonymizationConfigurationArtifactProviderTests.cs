// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Core.Features.Operations.Export;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.Models;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Azure.UnitTests.S3ObjectStorage
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.S3ObjectStorage)]
    public sealed class S3AnonymizationConfigurationArtifactProviderTests : IDisposable
    {
        private static readonly byte[] Configuration = Encoding.UTF8.GetBytes("{\"fhirVersion\":\"R4\",\"fhirPathRules\":[{\"path\":\"Patient.name\",\"method\":\"redact\"}]}");

        private readonly S3TestStore _s3 = new S3TestStore();
        private readonly S3AnonymizationConfigurationArtifactProvider _provider;

        public S3AnonymizationConfigurationArtifactProviderTests()
        {
            _s3.Handler.Put(S3TestStore.Bucket, "anonymization/anonymization-config.json", Configuration);
            _provider = new S3AnonymizationConfigurationArtifactProvider(_s3.Store, NullLogger<S3AnonymizationConfigurationArtifactProvider>.Instance);
        }

        public void Dispose()
        {
            _s3.Dispose();
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task GivenAConfiguration_WhenFetched_ThenItsBytesAreCopiedAndAnETagIsSentAsIfMatch(bool withETag, bool unquoted)
        {
            string eTag = InMemoryS3Handler.ETagOf(Configuration);
            string requestETag = withETag ? (unquoted ? eTag.Trim('"') : eTag) : null;
            using var target = new MemoryStream();

            await _provider.FetchAsync(Record("anonymization-config.json", requestETag), target, CancellationToken.None);

            Assert.Equal(Configuration, target.ToArray());
            InMemoryS3Handler.RecordedRequest get = Assert.Single(_s3.Handler.Requests, r => r.Method == "GET");
            Assert.Equal("anonymization/anonymization-config.json", get.Key);
            Assert.Equal(withETag ? eTag : null, get.IfMatch);
            _s3.AssertSignedWithoutSecret();
        }

        [Fact]
        public async Task GivenAStaleETag_WhenFetched_ThenAnonymizationConfigurationFetchExceptionIsThrownAndNothingIsCopied()
        {
            using var target = new MemoryStream();

            await Assert.ThrowsAsync<AnonymizationConfigurationFetchException>(
                () => _provider.FetchAsync(Record("anonymization-config.json", "\"00000000000000000000000000000000\""), target, CancellationToken.None));

            Assert.Equal(0, target.Length);
        }

        [Fact]
        public async Task GivenAMissingConfiguration_WhenFetched_ThenTheBlobProviderNotFoundMessageIsUsed()
        {
            using var target = new MemoryStream();

            FileNotFoundException exception = await Assert.ThrowsAsync<FileNotFoundException>(
                () => _provider.FetchAsync(Record("missing-config.json", null), target, CancellationToken.None));

            Assert.Equal("Anonymization configuration 'missing-config.json' not found. ", exception.Message);
            Assert.Equal(0, target.Length);
        }

        [Fact]
        public async Task GivenAConfigurationOverOneMegabyte_WhenFetched_ThenItIsRefusedFromItsMetadataWithoutDownloadingIt()
        {
            _s3.Handler.Put(S3TestStore.Bucket, "anonymization/too-large.json", new byte[(1024 * 1024) + 1]);
            using var target = new MemoryStream();

            AnonymizationConfigurationFetchException exception = await Assert.ThrowsAsync<AnonymizationConfigurationFetchException>(
                () => _provider.FetchAsync(Record("too-large.json", null), target, CancellationToken.None));

            Assert.Equal("Anonymization configuration is too large > 1MB.", exception.Message);
            Assert.Equal(0, target.Length);
            Assert.DoesNotContain(_s3.Handler.Requests, r => r.Method == "GET");
        }

        [Fact]
        public async Task GivenAContainerRegistryCollectionReference_WhenFetched_ThenItIsRefusedWithoutContactingAnyService()
        {
            using var target = new MemoryStream();
            ExportJobRecord record = Record("anonymization-config.json", null, "registry.azurecr.io/anonymization:v1");

            await Assert.ThrowsAsync<AnonymizationConfigurationFetchException>(() => _provider.FetchAsync(record, target, CancellationToken.None));

            Assert.Empty(_s3.Handler.Requests);
        }

        [Fact]
        public async Task GivenTheStoreIsUnreachable_WhenFetched_ThenTheFailureDoesNotNameTheEndpoint()
        {
            _s3.Handler.Interceptor = _ => throw new HttpRequestException("connection refused (synthetic) seaweedfs.unit.test");
            using var target = new MemoryStream();

            AnonymizationConfigurationFetchException exception = await Assert.ThrowsAsync<AnonymizationConfigurationFetchException>(
                () => _provider.FetchAsync(Record("anonymization-config.json", null), target, CancellationToken.None));

            Assert.DoesNotContain("seaweedfs.unit.test", exception.ToString(), StringComparison.Ordinal);
            Assert.All(_s3.Handler.Requests, r => Assert.Equal(S3TestStore.Host, r.Uri.Host));
        }

        private static ExportJobRecord Record(string location, string eTag, string collectionReference = null)
        {
            return new ExportJobRecord(
                new Uri("https://fhir.unit.test/$export"),
                ExportJobType.All,
                "ndjson",
                null,
                null,
                "hash",
                64,
                anonymizationConfigurationCollectionReference: collectionReference,
                anonymizationConfigurationLocation: location,
                anonymizationConfigurationFileETag: eTag);
        }
    }
}
