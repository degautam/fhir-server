// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Linq;
using Amazon.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.ExportDestinationClient;
using Microsoft.Health.Fhir.Core.Registration;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Azure.UnitTests.S3ObjectStorage
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.S3ObjectStorage)]
    public class S3ObjectStorageRegistrationExtensionsTests
    {
        [Fact]
        public void GivenTheS3Options_WhenRegistered_ThenOnlyS3ImplementationsAndNoAzureBlobTypesAreRegistered()
        {
            var services = new ServiceCollection();
            S3ObjectStorageOptions options = S3ObjectStorageOptions.Create(S3TestStore.Endpoint, S3TestStore.Bucket, "BASELINE-SENTINEL-AKID", "BASELINE-SENTINEL-SECRET");

            IFhirServerBuilder result = new TestFhirServerBuilder(services).AddS3ObjectStorage(options);

            Assert.Same(services, result.Services);
            Assert.Equal(typeof(S3ExportDestinationClient), Assert.Single(services, s => s.ServiceType == typeof(IExportDestinationClient)).ImplementationType);
            Assert.Equal(typeof(S3IntegrationDataStoreClient), Assert.Single(services, s => s.ServiceType == typeof(IIntegrationDataStoreClient)).ImplementationType);
            Assert.Equal(typeof(S3AnonymizationConfigurationArtifactProvider), Assert.Single(services, s => s.ServiceType == typeof(IArtifactProvider)).ImplementationType);
            Assert.Same(options, Assert.Single(services, s => s.ServiceType == typeof(IIntegrationDataStoreEndpoint)).ImplementationInstance);
            Assert.DoesNotContain(services, s => IsAzureType(s.ServiceType) || IsAzureType(s.ImplementationType));
        }

        [Fact]
        public async System.Threading.Tasks.Task GivenATransportFactoryInTheContainer_WhenTheStoreIsResolved_ThenTheProductionClientUsesIt()
        {
            using var handler = new InMemoryS3Handler(S3TestStore.Host, S3TestStore.Bucket);
            handler.Put(S3TestStore.Bucket, "import/patients.ndjson", new byte[] { 1, 2, 3 });
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(Options.Create(new IntegrationDataStoreConfiguration()));
            services.AddSingleton<HttpClientFactory>(new InMemoryS3Handler.Factory(handler));
            S3ObjectStorageOptions options = S3ObjectStorageOptions.Create(S3TestStore.Endpoint, S3TestStore.Bucket, "BASELINE-SENTINEL-AKID", "BASELINE-SENTINEL-SECRET");
            new TestFhirServerBuilder(services).AddS3ObjectStorage(options);

            using ServiceProvider provider = services.BuildServiceProvider();
            IIntegrationDataStoreClient client = provider.GetRequiredService<IIntegrationDataStoreClient>();
            var properties = await client.GetPropertiesAsync(new Uri($"{S3TestStore.Endpoint}/{S3TestStore.Bucket}/import/patients.ndjson"), default);

            Assert.Equal(3L, properties["Length"]);
            Assert.Same(provider.GetRequiredService<S3ObjectStore>(), provider.GetRequiredService<S3ObjectStore>());
            Assert.IsType<S3ExportDestinationClient>(provider.GetRequiredService<IExportDestinationClient>());
            Assert.IsType<S3AnonymizationConfigurationArtifactProvider>(provider.GetRequiredService<IArtifactProvider>());
            Assert.Single(handler.Requests);
        }

        [Fact]
        public void GivenNullArguments_WhenRegistering_ThenArgumentNullExceptionIsThrown()
        {
            S3ObjectStorageOptions options = S3ObjectStorageOptions.Create(S3TestStore.Endpoint, S3TestStore.Bucket, "a", "b");

            Assert.Throws<ArgumentNullException>(() => S3ObjectStorageRegistrationExtensions.AddS3ObjectStorage(null, options));
            Assert.Throws<ArgumentNullException>(() => new TestFhirServerBuilder(new ServiceCollection()).AddS3ObjectStorage(null));
        }

        private static bool IsAzureType(Type type)
        {
            return type != null
                && (type.Assembly.GetName().Name.StartsWith("Azure.", StringComparison.Ordinal)
                    || type.GetGenericArguments().Any(IsAzureType)
                    || (type.Namespace?.StartsWith("Microsoft.Health.Fhir.Azure.ExportDestinationClient", StringComparison.Ordinal) ?? false)
                    || (type.Namespace?.StartsWith("Microsoft.Health.Fhir.Azure.IntegrationDataStore", StringComparison.Ordinal) ?? false));
        }

        private sealed class TestFhirServerBuilder : IFhirServerBuilder
        {
            public TestFhirServerBuilder(IServiceCollection services)
            {
                Services = services;
            }

            public IServiceCollection Services { get; }
        }
    }
}
