// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Linq;
using System.Net.Http;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Health.Extensions.DependencyInjection;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Operations.ServiceCredentials
{
    /// <summary>
    /// <see cref="ServiceIdentityServiceCollectionExtensions.AddServiceIdentityCredential"/> replaces the Azure managed-identity
    /// registrations (as made by <c>OperationsModule</c>, <c>AddContainerRegistryTokenProvider</c>,
    /// <c>AddAzureIntegrationDataStoreClient</c> and <c>IdentityModule</c>) with the Keycloak service-account credential.
    /// Resolution constructs no Azure credential and sends no request.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.ServiceCredentials)]
    public sealed class ServiceIdentityServiceCollectionExtensionsTests : IDisposable
    {
        private readonly ServiceCredentialTestContext _context = new ServiceCredentialTestContext();

        public void Dispose()
        {
            _context.Dispose();
        }

        [Fact]
        public void GivenTheAzureRegistrations_WhenAddingTheServiceIdentityCredential_ThenOnlyTheKeycloakCredentialRemainsRegistered()
        {
            IServiceCollection services = NewServicesWithAzureRegistrations();

            services.AddServiceIdentityCredential(_context.Options);

            ServiceDescriptor tokenCredential = Assert.Single(services, d => d.ServiceType == typeof(TokenCredential));
            Assert.NotEqual(typeof(DefaultAzureCredential), tokenCredential.ImplementationType);
            ServiceDescriptor accessTokenProvider = Assert.Single(services, d => d.ServiceType == typeof(IAccessTokenProvider));
            Assert.Equal(typeof(KeycloakServiceAccountAccessTokenProvider), accessTokenProvider.ImplementationType);
            Assert.DoesNotContain(services, d => d.ServiceType == typeof(IAccessTokenProvider) && d.ImplementationType == typeof(AzureAccessTokenProvider));
            Assert.DoesNotContain(services, d => IsAzureIdentityType(d.ServiceType) || IsAzureIdentityType(d.ImplementationType) || IsAzureIdentityType(d.ImplementationInstance?.GetType()));
        }

        [Fact]
        public void GivenTheServiceIdentityCredential_WhenResolvingBothServices_ThenTheyShareOneKeycloakCredential()
        {
            IServiceCollection services = NewServicesWithAzureRegistrations();
            ServiceIdentityOptions options = _context.Options;
            services.AddServiceIdentityCredential(options);

            using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
            TokenCredential credential = provider.GetRequiredService<TokenCredential>();
            IAccessTokenProvider accessTokenProvider = provider.GetRequiredService<IAccessTokenProvider>();

            Assert.IsType<KeycloakServiceAccountTokenCredential>(credential);
            Assert.IsType<KeycloakServiceAccountAccessTokenProvider>(accessTokenProvider);
            Assert.Same(credential, accessTokenProvider.TokenCredential);
            Assert.Same(credential, provider.GetRequiredService<TokenCredential>());
            Assert.NotEqual("Azure.Identity", credential.GetType().Assembly.GetName().Name);
            Assert.Same(options, provider.GetRequiredService<ServiceIdentityOptions>());
        }

        [Fact]
        public void GivenTheServiceIdentityCredential_WhenCreatingItsHttpClient_ThenItIsBounded()
        {
            IServiceCollection services = NewServicesWithAzureRegistrations();
            services.AddServiceIdentityCredential(_context.Options);

            using ServiceProvider provider = services.BuildServiceProvider();
            using HttpClient client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(KeycloakServiceAccountTokenCredential.HttpClientName);

            Assert.Equal(TimeSpan.FromSeconds(30), client.Timeout);
            Assert.Equal(256 * 1024, client.MaxResponseContentBufferSize);
        }

        [Fact]
        public void GivenMissingArguments_WhenAddingTheServiceIdentityCredential_ThenArgumentNullExceptionIsThrown()
        {
            Assert.Throws<ArgumentNullException>(() => ServiceIdentityServiceCollectionExtensions.AddServiceIdentityCredential(null, _context.Options));
            Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddServiceIdentityCredential(null));
        }

        private static IServiceCollection NewServicesWithAzureRegistrations()
        {
            IServiceCollection services = new ServiceCollection();
            services.AddLogging();

            // The Azure registrations, as the production modules make them.
            services.AddSingleton<TokenCredential, DefaultAzureCredential>();
            for (int i = 0; i < 3; i++)
            {
                services.Add<AzureAccessTokenProvider>()
                    .Transient()
                    .AsService<IAccessTokenProvider>();
            }

            return services;
        }

        private static bool IsAzureIdentityType(Type type)
        {
            return type != null && type.Assembly.GetName().Name == "Azure.Identity";
        }
    }
}
