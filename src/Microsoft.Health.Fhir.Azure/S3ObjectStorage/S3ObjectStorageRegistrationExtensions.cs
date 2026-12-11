// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Amazon.Runtime;
using EnsureThat;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Health.Extensions.DependencyInjection;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.ExportDestinationClient;
using Microsoft.Health.Fhir.Core.Registration;

namespace Microsoft.Health.Fhir.Azure.S3ObjectStorage
{
    public static class S3ObjectStorageRegistrationExtensions
    {
        /// <summary>
        /// Registers the S3 object store (SeaweedFS on Azure Local) as the <c>$export</c> destination, the <c>$import</c>
        /// integration data store and the source of anonymization configurations. Use it instead of
        /// <see cref="FhirServerBuilderAzureRegistrationExtensions.AddAzureExportDestinationClient"/>,
        /// <see cref="FhirServerBuilderAzureRegistrationExtensions.AddAzureExportClientInitializer"/> and
        /// <see cref="FhirServerBuilderAzureRegistrationExtensions.AddAzureIntegrationDataStoreClient"/>: no Azure Blob client,
        /// initializer or credential is registered.
        /// </summary>
        /// <remarks>
        /// The S3 client is created once, from <paramref name="options"/>. A <see cref="HttpClientFactory"/> registered in the
        /// container replaces the SDK's default HTTP transport; production registers none.
        /// </remarks>
        /// <param name="fhirServerBuilder">The FHIR server builder.</param>
        /// <param name="options">The validated store settings, from <see cref="S3ObjectStorageOptions.Read"/>.</param>
        /// <returns>The builder.</returns>
        public static IFhirServerBuilder AddS3ObjectStorage(this IFhirServerBuilder fhirServerBuilder, S3ObjectStorageOptions options)
        {
            EnsureArg.IsNotNull(fhirServerBuilder, nameof(fhirServerBuilder));
            EnsureArg.IsNotNull(options, nameof(options));

            IServiceCollection services = fhirServerBuilder.Services;

            services.AddSingleton(options);
            services.AddSingleton<IIntegrationDataStoreEndpoint>(options);
            services.AddSingleton(provider => new S3ObjectStore(options, S3ObjectStore.CreateClient(options, provider.GetService<HttpClientFactory>())));

            services.Add<S3ExportDestinationClient>()
                .Transient()
                .AsService<IExportDestinationClient>();

            services.Add<S3AnonymizationConfigurationArtifactProvider>()
                .Transient()
                .AsService<IArtifactProvider>();

            services.Add<S3IntegrationDataStoreClient>()
                .Transient()
                .AsService<IIntegrationDataStoreClient>();

            return fhirServerBuilder;
        }
    }
}
