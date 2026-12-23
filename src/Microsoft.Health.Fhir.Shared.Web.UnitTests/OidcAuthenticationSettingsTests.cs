// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Features;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Web;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Shared.Web.UnitTests
{
    /// <summary>
    /// Sign-in settings for an OpenID Connect issuer other than Microsoft Entra ID (a Keycloak realm on Azure Local).
    /// Only settings change: the JWT bearer handler keeps validating signature, issuer, audience and lifetime through the
    /// realm's discovery document. Startup fails, naming the setting and never its value, when a required value is missing.
    /// Synthetic values only; hosts use the reserved <c>.test</c> domain. Nothing is contacted.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.KeycloakAuthentication)]
    public class OidcAuthenticationSettingsTests
    {
        private const string KeycloakAuthority = "https://keycloak.unit.test/realms/fhir";
        private const string KeycloakAudience = "fhir-api";
        private const string Sentinel = "SYNTHETIC-SENTINEL-4f2a";

        [Theory]
        [InlineData(KeycloakAuthority, KeycloakAudience)]
        [InlineData(KeycloakAuthority + "/", KeycloakAudience)]
        [InlineData("https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001", null)]
        [InlineData("https://entra.unit.test/00000000-0000-0000-0000-000000000001/v2.0", "")]
        [InlineData(null, null)]
        [InlineData("", null)]
        [InlineData("   ", null)]
        public void GivenSecurityEnabled_WhenTheSettingsAreUsableOrTheAuthorityIsEntraOrUnset_ThenValidationPasses(string authority, string audience)
        {
            OidcAuthenticationSettings.Validate(CreateSecurityConfiguration(true, authority, audience));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void GivenAKeycloakAuthority_WhenTheAudienceIsMissing_ThenValidationFailsNamingTheSetting(string audience)
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => OidcAuthenticationSettings.Validate(CreateSecurityConfiguration(true, KeycloakAuthority, audience)));

            Assert.Contains("'FhirServer__Security__Authentication__Audience'", exception.Message, StringComparison.Ordinal);
            Assert.Contains("'FhirServer:Security:Authentication:Audience'", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("keycloak.unit.test", exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData("http://keycloak.unit.test/realms/" + Sentinel)]
        [InlineData("keycloak.unit.test/realms/" + Sentinel)]
        [InlineData("ftp://keycloak.unit.test/realms/" + Sentinel)]
        [InlineData("https://+:44348/" + Sentinel)]
        public void GivenANonEntraAuthority_WhenItIsNotAnAbsoluteHttpsUri_ThenValidationFailsNamingTheSettingWithoutItsValue(string authority)
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => OidcAuthenticationSettings.Validate(CreateSecurityConfiguration(true, authority, KeycloakAudience)));

            Assert.Contains("'FhirServer__Security__Authentication__Authority'", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Sentinel, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("keycloak.unit.test", exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void GivenSecurityDisabled_WhenTheSettingsAreIncomplete_ThenNothingIsRequired()
        {
            OidcAuthenticationSettings.Validate(CreateSecurityConfiguration(false, "http://keycloak.unit.test/realms/fhir", null));
        }

        [Theory]
        [InlineData("http://keycloak.platform.unit.test/realms/" + Sentinel + "/.well-known/openid-configuration")]
        [InlineData("keycloak.platform.unit.test/realms/" + Sentinel)]
        public void GivenAKeycloakRealm_WhenTheMetadataAddressIsNotAnAbsoluteHttpsUri_ThenValidationFailsNamingTheSettingWithoutItsValue(string metadataAddress)
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => OidcAuthenticationSettings.Validate(CreateSecurityConfiguration(true, KeycloakAuthority, KeycloakAudience, metadataAddress)));

            Assert.Contains("'FhirServer__Security__Authentication__MetadataAddress'", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Sentinel, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("keycloak.platform.unit.test", exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void GivenAKeycloakRealmWithAMetadataAddress_WhenConfiguringServices_ThenSigningKeysComeFromThereAndTheIssuerIsUnchanged()
        {
            const string metadataAddress = "https://keycloak.platform.unit.test:8443/realms/fhir/.well-known/openid-configuration";
            IConfiguration configuration = BuildConfiguration(KeycloakAuthority, KeycloakAudience, metadataAddress: metadataAddress);
            var services = new ServiceCollection();
            services.AddSingleton(configuration);
            services.AddLogging();

            new Startup(configuration).ConfigureServices(services);

            using ServiceProvider provider = services.BuildServiceProvider();
            JwtBearerOptions options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
            Assert.Equal(KeycloakAuthority, options.Authority);
            Assert.Equal(metadataAddress, options.MetadataAddress);
            Assert.Equal(KeycloakAudience, options.Audience);
            Assert.True(options.RequireHttpsMetadata);
            Assert.True(options.TokenValidationParameters.ValidateIssuer);
            Assert.Equal(
                $"Bearer authorization_uri=\"{KeycloakAuthority}\", resource_id=\"{KeycloakAudience}\", realm=\"{KeycloakAudience}\"",
                options.Challenge);
        }

        [Fact]
        public void GivenAKeycloakRealm_WhenConfiguringServices_ThenTheJwtBearerHandlerValidatesAgainstTheRealmWithUnchangedClaims()
        {
            IConfiguration configuration = BuildConfiguration(KeycloakAuthority, KeycloakAudience);
            var services = new ServiceCollection();
            services.AddSingleton(configuration);
            services.AddLogging();

            new Startup(configuration).ConfigureServices(services);

            using ServiceProvider provider = services.BuildServiceProvider();
            JwtBearerOptions options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
            Assert.Equal(KeycloakAuthority, options.Authority);
            Assert.Equal(KeycloakAudience, options.Audience);
            Assert.Equal(KeycloakAuthority + "/.well-known/openid-configuration", options.MetadataAddress);
            Assert.True(options.RequireHttpsMetadata);
            Assert.False(options.MapInboundClaims);
            Assert.Equal("roles", options.TokenValidationParameters.RoleClaimType);
            Assert.True(options.TokenValidationParameters.ValidateIssuer);
            Assert.True(options.TokenValidationParameters.ValidateAudience);
            Assert.True(options.TokenValidationParameters.ValidateLifetime);
            Assert.True(options.TokenValidationParameters.RequireSignedTokens);
            Assert.Equal(
                $"Bearer authorization_uri=\"{KeycloakAuthority}\", resource_id=\"{KeycloakAudience}\", realm=\"{KeycloakAudience}\"",
                options.Challenge);
            Assert.NotNull(options.ConfigurationManager);
        }

        [Fact]
        public void GivenAKeycloakRealmWithoutAudience_WhenConfiguringServices_ThenStartupFailsNamingTheSetting()
        {
            IConfiguration configuration = BuildConfiguration(KeycloakAuthority, null);
            var services = new ServiceCollection();

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => new Startup(configuration).ConfigureServices(services));

            Assert.Contains("'FhirServer__Security__Authentication__Audience'", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("keycloak.unit.test", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(services, d => d.ServiceType.FullName == typeof(JwtBearerHandler).FullName);
        }

        [Fact]
        public void GivenAnEntraAuthority_WhenConfiguringServices_ThenTheJwtBearerHandlerIsConfiguredAsBefore()
        {
            const string entraAuthority = "https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001/v2.0";
            const string entraAudience = "https://fhir.azure.unit.test";
            IConfiguration configuration = BuildConfiguration(entraAuthority, entraAudience, enableAadSmartOnFhirProxy: true);
            var services = new ServiceCollection();
            services.AddSingleton(configuration);
            services.AddLogging();

            new Startup(configuration).ConfigureServices(services);

            using ServiceProvider provider = services.BuildServiceProvider();
            JwtBearerOptions options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
            Assert.Equal(entraAuthority, options.Authority);
            Assert.Equal(entraAudience, options.Audience);
            Assert.False(options.MapInboundClaims);
            Assert.Equal("roles", options.TokenValidationParameters.RoleClaimType);
            Assert.True(provider.GetRequiredService<IOptions<SecurityConfiguration>>().Value.EnableAadSmartOnFhirProxy);
        }

        private static SecurityConfiguration CreateSecurityConfiguration(bool enabled, string authority, string audience, string metadataAddress = null)
        {
            return new SecurityConfiguration
            {
                Enabled = enabled,
                Authentication = new AuthenticationConfiguration
                {
                    Authority = authority,
                    Audience = audience,
                    MetadataAddress = metadataAddress,
                },
            };
        }

        private static IConfiguration BuildConfiguration(string authority, string audience, bool enableAadSmartOnFhirProxy = false, string metadataAddress = null)
        {
            var settings = new Dictionary<string, string>
            {
                ["DataStore"] = KnownDataStores.SqlServer,
                ["SqlServer:ConnectionString"] = "Server=mssql.unit.test;Initial Catalog=fhir;Integrated Security=true;Encrypt=True",
                ["TaskHosting:Enabled"] = "false",
                ["Telemetry:Provider"] = "None",
                ["FhirServer:Security:Enabled"] = "true",
                ["FhirServer:Security:Authorization:Enabled"] = "true",
                ["FhirServer:Security:EnableAadSmartOnFhirProxy"] = enableAadSmartOnFhirProxy.ToString(),
                ["FhirServer:Security:Authentication:Authority"] = authority,
                ["FhirServer:Security:Authentication:Audience"] = audience,
                ["FhirServer:Security:Authentication:MetadataAddress"] = metadataAddress,
            };

            return new ConfigurationBuilder().AddInMemoryCollection(settings.Where(s => s.Value != null)).Build();
        }
    }
}
