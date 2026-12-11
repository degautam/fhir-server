// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Health.Fhir.Azure;
using Microsoft.Health.Fhir.Azure.ExportDestinationClient;
using Microsoft.Health.Fhir.Azure.IntegrationDataStore;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;
using Microsoft.Health.Fhir.Core.Features;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.ExportDestinationClient;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Web;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Shared.Web.UnitTests
{
    /// <summary>
    /// Object storage selection in <see cref="Startup.ConfigureServices"/>: without <c>CONNECTION_STORAGE_*</c> the Azure Blob
    /// registrations are unchanged; with them (Radius connection <c>storage</c> on Azure Local) the S3 implementations are
    /// registered and no Azure Blob client, initializer or credential. Services are resolved but nothing is contacted.
    /// Synthetic values only; hosts use the reserved <c>.test</c> domain.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.S3ObjectStorage)]
    public sealed class StartupObjectStorageTests
    {
        private const string Endpoint = "https://seaweedfs.unit.test:8333";
        private const string AccessKeyId = "BASELINE-SENTINEL-AKID";
        private const string SecretAccessKey = "BASELINE-SENTINEL-SECRET";

        [Fact]
        public void GivenAzureStorageAccountUris_WhenConfiguringServices_ThenTheAzureBlobManagedIdentityRegistrationsAreUnchanged()
        {
            IServiceCollection services = ConfigureServices(
                ("FhirServer:Operations:Export:StorageAccountUri", "https://baselinestorage.blob.core.windows.net"),
                ("FhirServer:Operations:IntegrationDataStore:StorageAccountUri", "https://baselinestorage.blob.core.windows.net"));

            AssertImplementation<IExportDestinationClient, AzureExportDestinationClient>(services);
            AssertImplementation<IExportClientInitializer<BlobServiceClient>, AzureAccessTokenClientInitializer>(services);
            AssertImplementation<IIntegrationDataStoreClientInitializer, AzureAccessTokenClientInitializerV2>(services);
            AssertImplementation<IIntegrationDataStoreClient, AzureBlobIntegrationDataStoreClient>(services);
            AssertImplementation<IArtifactProvider, AnonymizationConfigurationArtifactProvider>(services);
            AssertNoS3Registration(services);
        }

        [Fact]
        public void GivenAzureConnectionStrings_WhenConfiguringServices_ThenTheAzureBlobConnectionStringRegistrationsAreUnchanged()
        {
            IServiceCollection services = ConfigureServices(
                ("FhirServer:Operations:Export:StorageAccountConnection", "UseDevelopmentStorage=true"),
                ("FhirServer:Operations:IntegrationDataStore:StorageAccountConnection", "UseDevelopmentStorage=true"));

            AssertImplementation<IExportDestinationClient, AzureExportDestinationClient>(services);
            AssertImplementation<IExportClientInitializer<BlobServiceClient>, AzureConnectionStringClientInitializer>(services);
            AssertImplementation<IIntegrationDataStoreClientInitializer, AzureConnectionStringClientInitializerV2>(services);
            AssertImplementation<IIntegrationDataStoreClient, AzureBlobIntegrationDataStoreClient>(services);
            AssertNoS3Registration(services);
        }

        [Fact]
        public void GivenTheStorageConnectionValues_WhenConfiguringServices_ThenOnlyTheS3ImplementationsAreRegisteredAndResolved()
        {
            IServiceCollection services = ConfigureServices(
                ("CONNECTION_STORAGE_ENDPOINT", Endpoint),
                ("CONNECTION_STORAGE_CONTAINERNAME", "fhir.exports"),
                ("CONNECTION_STORAGE_ACCESSKEYID", AccessKeyId),
                ("CONNECTION_STORAGE_SECRETACCESSKEY", SecretAccessKey));

            AssertImplementation<IExportDestinationClient, S3ExportDestinationClient>(services);
            AssertImplementation<IIntegrationDataStoreClient, S3IntegrationDataStoreClient>(services);
            AssertImplementation<IArtifactProvider, S3AnonymizationConfigurationArtifactProvider>(services);
            Assert.DoesNotContain(services, d => IsAzureStorageType(d.ServiceType) || IsAzureStorageType(d.ImplementationType));

            // Construction only: the S3 client is created, but no request is sent.
            using ServiceProvider provider = services.BuildServiceProvider();
            Assert.IsType<S3ExportDestinationClient>(provider.GetRequiredService<IExportDestinationClient>());
            Assert.IsType<S3IntegrationDataStoreClient>(provider.GetRequiredService<IIntegrationDataStoreClient>());
            Assert.IsType<S3AnonymizationConfigurationArtifactProvider>(provider.GetRequiredService<IArtifactProvider>());
            Assert.Equal(new Uri(Endpoint), provider.GetRequiredService<IIntegrationDataStoreEndpoint>().Endpoint);
            Assert.Equal("fhir.exports", provider.GetRequiredService<S3ObjectStore>().BucketName);
            Assert.Null(provider.GetService<IExportClientInitializer<BlobServiceClient>>());
            Assert.Null(provider.GetService<IIntegrationDataStoreClientInitializer>());
        }

        [Theory]
        [InlineData("CONNECTION_STORAGE_SECRETACCESSKEY")]
        [InlineData("CONNECTION_STORAGE_CONTAINERNAME")]
        public void GivenIncompleteStorageConnectionValues_WhenConfiguringServices_ThenStartupFailsNamingTheMissingSettingWithoutAnyValue(string missing)
        {
            var settings = new List<(string, string)>
            {
                ("CONNECTION_STORAGE_ENDPOINT", Endpoint),
                ("CONNECTION_STORAGE_CONTAINERNAME", "fhir.exports"),
                ("CONNECTION_STORAGE_ACCESSKEYID", AccessKeyId),
                ("CONNECTION_STORAGE_SECRETACCESSKEY", SecretAccessKey),
            };
            settings.RemoveAll(s => s.Item1 == missing);

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => ConfigureServices(settings.ToArray()));

            Assert.Contains(missing, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("BASELINE-SENTINEL", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("seaweedfs.unit.test", exception.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void GivenS3AndAzureStorage_WhenConfiguringServices_ThenStartupFailsInsteadOfChoosingOne()
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => ConfigureServices(
                ("CONNECTION_STORAGE_ENDPOINT", Endpoint),
                ("CONNECTION_STORAGE_CONTAINERNAME", "fhir.exports"),
                ("CONNECTION_STORAGE_ACCESSKEYID", AccessKeyId),
                ("CONNECTION_STORAGE_SECRETACCESSKEY", SecretAccessKey),
                ("FhirServer:Operations:Export:StorageAccountUri", "https://baselinestorage.blob.core.windows.net")));

            Assert.Contains("CONNECTION_STORAGE_ENDPOINT", exception.Message, StringComparison.Ordinal);
            Assert.Contains("FhirServer:Operations:Export:StorageAccountUri", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("BASELINE-SENTINEL", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("baselinestorage.blob.core.windows.net", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("seaweedfs.unit.test", exception.Message, StringComparison.Ordinal);
        }

        private static void AssertImplementation<TService, TImplementation>(IServiceCollection services)
        {
            ServiceDescriptor descriptor = services.Last(d => d.ServiceType == typeof(TService));
            Assert.Equal(typeof(TImplementation), descriptor.ImplementationType);
        }

        private static void AssertNoS3Registration(IServiceCollection services)
        {
            Assert.DoesNotContain(services, d => d.ServiceType.Namespace == typeof(S3ObjectStore).Namespace || d.ImplementationType?.Namespace == typeof(S3ObjectStore).Namespace);
            Assert.DoesNotContain(services, d => d.ServiceType == typeof(IIntegrationDataStoreEndpoint));
        }

        private static bool IsAzureStorageType(Type type)
        {
            return type != null
                && (type.Assembly.GetName().Name == "Azure.Storage.Blobs"
                    || type.GetGenericArguments().Any(IsAzureStorageType)
                    || type.Namespace == typeof(AzureExportDestinationClient).Namespace
                    || type.Namespace == typeof(AzureBlobIntegrationDataStoreClient).Namespace
                    || type == typeof(AnonymizationConfigurationArtifactProvider));
        }

        private static IServiceCollection ConfigureServices(params (string Key, string Value)[] storageSettings)
        {
            var settings = new Dictionary<string, string>
            {
                ["DataStore"] = KnownDataStores.SqlServer,
                ["SqlServer:ConnectionString"] = "Server=mssql.unit.test;Initial Catalog=fhir;Integrated Security=true;Encrypt=True",
                ["FhirServer:Security:Enabled"] = "false",
                ["FhirServer:Operations:Export:Enabled"] = "true",
                ["FhirServer:Operations:Import:Enabled"] = "true",
                ["TaskHosting:Enabled"] = "false",
                ["Telemetry:Exporter"] = "None",
            };

            foreach ((string key, string value) in storageSettings)
            {
                settings[key] = value;
            }

            IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            IServiceCollection services = new ServiceCollection();
            services.AddSingleton(configuration);
            services.AddLogging();
            services.AddSingleton(Substitute.For<IHostApplicationLifetime>());

            new Startup(configuration).ConfigureServices(services);

            return services;
        }
    }
}
