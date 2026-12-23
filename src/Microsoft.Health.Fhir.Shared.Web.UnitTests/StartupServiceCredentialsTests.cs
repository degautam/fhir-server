// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Health.Fhir.Core.Features;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Web;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Shared.Web.UnitTests
{
    /// <summary>
    /// Service credential selection in <see cref="Startup.ConfigureServices"/>: <c>IDENTITY_TOKEN_FILE</c>, <c>IDENTITY_CLIENT_ID</c>
    /// and <c>IDENTITY_TOKEN_ENDPOINT</c> select the Keycloak service-account credential (Azure Local); without them the Azure
    /// managed-identity registrations are unchanged. Services are resolved but no token is requested, so nothing is contacted.
    /// Synthetic values only; hosts use the reserved <c>.test</c> domain.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.ServiceCredentials)]
    public sealed class StartupServiceCredentialsTests : IDisposable
    {
        private const string ClientId = "BASELINE-SENTINEL-CLIENT";
        private const string TokenEndpoint = "https://keycloak.unit.test/realms/fhir/protocol/openid-connect/token";

        private readonly string _tokenFile = Path.Combine(Path.GetTempPath(), "fhir-sa-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            File.Delete(_tokenFile);
        }

        [Fact]
        public void GivenAllIdentitySettings_WhenConfiguringServices_ThenTheKeycloakCredentialReplacesEveryManagedIdentityRegistration()
        {
            IServiceCollection services = ConfigureServices(
                ("IDENTITY_TOKEN_FILE", _tokenFile),
                ("IDENTITY_CLIENT_ID", ClientId),
                ("IDENTITY_TOKEN_ENDPOINT", TokenEndpoint));

            Assert.Single(services, d => d.ServiceType == typeof(TokenCredential));
            ServiceDescriptor accessTokenProvider = Assert.Single(services, d => d.ServiceType == typeof(IAccessTokenProvider));
            Assert.Equal(typeof(KeycloakServiceAccountAccessTokenProvider), accessTokenProvider.ImplementationType);
            Assert.DoesNotContain(services, d => IsAzureIdentityType(d.ServiceType) || IsAzureIdentityType(d.ImplementationType) || IsAzureIdentityType(d.ImplementationInstance?.GetType()));

            using ServiceProvider provider = services.BuildServiceProvider();
            TokenCredential credential = provider.GetRequiredService<TokenCredential>();
            IAccessTokenProvider tokenProvider = provider.GetRequiredService<IAccessTokenProvider>();

            Assert.IsType<KeycloakServiceAccountTokenCredential>(credential);
            Assert.IsType<KeycloakServiceAccountAccessTokenProvider>(tokenProvider);
            Assert.Same(credential, tokenProvider.TokenCredential);
            Assert.False(IsAzureIdentityType(credential.GetType()));
        }

        [Fact]
        public void GivenNoIdentitySetting_WhenConfiguringServices_ThenTheAzureManagedIdentityRegistrationsAreUnchanged()
        {
            IServiceCollection services = ConfigureServices();

            ServiceDescriptor tokenCredential = Assert.Single(services, d => d.ServiceType == typeof(TokenCredential));
            Assert.Equal(typeof(DefaultAzureCredential), tokenCredential.ImplementationType);
            Assert.DoesNotContain(services, d => d.ServiceType == typeof(KeycloakServiceAccountTokenCredential));
            Assert.DoesNotContain(services, d => d.ImplementationType == typeof(KeycloakServiceAccountAccessTokenProvider));

            // Construction only: neither credential requests a token here.
            using ServiceProvider provider = services.BuildServiceProvider();
            IAccessTokenProvider tokenProvider = provider.GetRequiredService<IAccessTokenProvider>();
            Assert.IsType<AzureAccessTokenProvider>(tokenProvider);
            Assert.IsType<ManagedIdentityCredential>(tokenProvider.TokenCredential);
            Assert.IsType<DefaultAzureCredential>(provider.GetRequiredService<TokenCredential>());
        }

        [Theory]
        [InlineData(false, true, true, "IDENTITY_TOKEN_FILE")]
        [InlineData(true, false, true, "IDENTITY_CLIENT_ID")]
        [InlineData(true, true, false, "IDENTITY_TOKEN_ENDPOINT")]
        public void GivenPartialIdentitySettings_WhenConfiguringServices_ThenStartupFailsNamingTheMissingSettingWithoutAnyValue(bool tokenFile, bool clientId, bool endpoint, string missing)
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => ConfigureServices(
                ("IDENTITY_TOKEN_FILE", tokenFile ? _tokenFile : null),
                ("IDENTITY_CLIENT_ID", clientId ? ClientId : null),
                ("IDENTITY_TOKEN_ENDPOINT", endpoint ? TokenEndpoint : null)));

            Assert.Contains(missing, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("BASELINE-SENTINEL", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("keycloak.unit.test", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(_tokenFile, exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void GivenAnHttpTokenEndpoint_WhenConfiguringServices_ThenStartupFailsNamingTheSetting()
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => ConfigureServices(
                ("IDENTITY_TOKEN_FILE", _tokenFile),
                ("IDENTITY_CLIENT_ID", ClientId),
                ("IDENTITY_TOKEN_ENDPOINT", "http://keycloak.unit.test/realms/fhir/protocol/openid-connect/token")));

            Assert.Contains("IDENTITY_TOKEN_ENDPOINT", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("keycloak.unit.test", exception.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void GivenTheTokenFileIsNotMountedYet_WhenConfiguringServices_ThenStartupSucceedsBecauseTheFileIsReadPerRequest()
        {
            Assert.False(File.Exists(_tokenFile));

            IServiceCollection services = ConfigureServices(
                ("IDENTITY_TOKEN_FILE", _tokenFile),
                ("IDENTITY_CLIENT_ID", ClientId),
                ("IDENTITY_TOKEN_ENDPOINT", TokenEndpoint));

            Assert.Contains(services, d => d.ServiceType == typeof(KeycloakServiceAccountTokenCredential));
        }

        private static IServiceCollection ConfigureServices(params (string Key, string Value)[] identitySettings)
        {
            var settings = new Dictionary<string, string>
            {
                ["DataStore"] = KnownDataStores.SqlServer,
                ["SqlServer:ConnectionString"] = "Server=mssql.unit.test;Initial Catalog=fhir;Integrated Security=true;Encrypt=True",
                ["FhirServer:Security:Enabled"] = "false",
                ["TaskHosting:Enabled"] = "false",
                ["Telemetry:Exporter"] = "None",
            };

            foreach ((string key, string value) in identitySettings)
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

        private static bool IsAzureIdentityType(Type type)
        {
            return type != null && type.Assembly.GetName().Name == "Azure.Identity";
        }
    }
}
