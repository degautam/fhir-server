// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Frozen cases for the Azure Local secrets branch (<c>KeyVault:Endpoint</c> unset or empty): secret-backed settings come
    /// from <c>Section__Key</c> environment variables injected from Kubernetes Secrets created on site, through the production
    /// R4 configuration composition and options binding, with no vault provider, client, credential or outbound request.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.SecretsConfiguration)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class LocalSecretsCompositionTests : SecretsConfigurationTestBase
    {
        [Fact]
        public void GivenNoKeyVaultEndpoint_WhenComposingTheR4Host_ThenEnvironmentSecretsReachConfigurationAndOptionsWithoutAnyVault()
        {
            // TC-R4WEB-001
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.base.env.json");
            JsonObject expected = BaselineTestData.Load("expectations/configuration/local.base.expected.json");

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            Assert.Empty(args);
            AssertConfigurationValues(configuration, expected["configuration"].AsObject());
            AssertBoundOptions(host.Services, expected["boundOptions"].AsObject());
            AssertNoVaultOrCredential(configuration);
            AssertNoOutboundRequests();
            AssertNoDisclosure(null);
        }

        [Fact]
        public void GivenAnEmptyKeyVaultEndpoint_WhenComposingTheR4Host_ThenTheLocalBranchIsSelected()
        {
            // TC-R4WEB-002
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.base.env.json")
                .Concat(BaselineTestData.ReadStrings(EndpointGateCase("TC-R4WEB-002")["commandLine"]))
                .ToArray();
            JsonObject expected = BaselineTestData.Load("expectations/configuration/local.base.expected.json");

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            Assert.Equal(string.Empty, configuration["KeyVault:Endpoint"]);
            AssertConfigurationValues(configuration, expected["configuration"].AsObject());
            AssertBoundOptions(host.Services, expected["boundOptions"].AsObject());
            AssertNoVaultOrCredential(configuration);
            AssertNoOutboundRequests();
        }

        [Fact]
        public void GivenMixedCaseFourLevelEnvironmentNames_WhenComposingTheR4Host_ThenTheyBindToCanonicalKeysAndOptions()
        {
            // TC-R4WEB-003
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.mixed-case-nesting.env.json");
            JsonObject expected = BaselineTestData.Load("expectations/configuration/local.mixed-case-nesting.expected.json");

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            AssertConfigurationValues(configuration, expected["configuration"].AsObject());
            AssertBoundOptions(host.Services, expected["boundOptions"].AsObject());
            AssertNoVaultOrCredential(configuration);
            AssertNoOutboundRequests();
        }

        [Fact]
        public void GivenAJsonDictionaryEnvironmentValue_WhenComposingTheR4Host_ThenItIsExpandedAndBoundWhileBraceTextStaysScalar()
        {
            // TC-R4WEB-004
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.dictionary-expansion.env.json");
            JsonObject expected = BaselineTestData.Load("expectations/configuration/local.dictionary-expansion.expected.json");

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            AssertConfigurationValues(configuration, expected["configuration"].AsObject());
            AssertSectionChildren(configuration, expected["sectionChildren"].AsObject());
            AssertBoundOptions(host.Services, expected["boundOptions"].AsObject());
            Assert.Equal("{not-json}", configuration["BaselineProbe:BraceNotJson"]);
            AssertNoVaultOrCredential(configuration);
            AssertNoOutboundRequests();
        }

        [Fact]
        public void GivenReservedCharactersUnicodeAndPadding_WhenComposingTheR4Host_ThenValuesArePreservedOrdinally()
        {
            // TC-R4WEB-005
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.special-values.env.json");
            JsonObject expected = BaselineTestData.Load("expectations/configuration/local.special-values.expected.json");

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            AssertConfigurationValues(configuration, expected["configuration"].AsObject());
            AssertSectionChildren(configuration, expected["sectionChildren"].AsObject());
            AssertBoundOptions(host.Services, expected["boundOptions"].AsObject());
            AssertNoVaultOrCredential(configuration);
            AssertNoOutboundRequests();
            AssertNoDisclosure(null);
        }

        [Fact]
        public void GivenTheDevelopmentAuthSourceOnTheLocalBranch_WhenComposingTheR4Host_ThenTheExistingSourceOrderIsKeptWithoutVaultOrUserSecrets()
        {
            // TC-R4WEB-006
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.dev-auth.env.json", DevAuthPlaceholders());
            JsonObject expected = BaselineTestData.Load("expectations/configuration/provider-order.expected.json")["local"].AsObject();

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            AssertProviderOrder(configuration, expected);
            AssertConfigurationValues(configuration, expected["effectiveValues"].AsObject());
            AssertNoVaultOrCredential(configuration);
            AssertNoOutboundRequests();
        }

        [Fact]
        public void GivenManagedIdentityVariablesWithoutAnEndpoint_WhenComposingTheR4Host_ThenNoVaultOrCredentialIsUsed()
        {
            // TC-R4WEB-020
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.identity-env-present.env.json");
            JsonObject expected = BaselineTestData.Load("expectations/configuration/conditional-requirements.expected.json")["TC-R4WEB-020"].AsObject();

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            Assert.False(expected["startupThrows"].GetValue<bool>());
            AssertConfigurationValues(configuration, expected["configuration"].AsObject());
            AssertNoVaultOrCredential(configuration);
            AssertNoOutboundRequests();
            Assert.DoesNotContain(OutboundRequestTripwire.Instance.HttpRequests, r => r.Request.Contains("identity.baseline.test", System.StringComparison.OrdinalIgnoreCase));
            AssertNoDisclosure(null, "BASELINE-SENTINEL-IDENTITY-HEADER");
        }

        [Fact]
        public void GivenARotatedEnvironmentValue_WhenTheHostIsRestarted_ThenOnlyTheNewHostReadsTheNewValue()
        {
            // TC-R4WEB-023
            // Arrange
            JsonObject rotation = BaselineTestData.Load("configuration/local.rotation.env.json");
            JsonObject expected = BaselineTestData.Load("expectations/configuration/rotation.expected.json")["local"].AsObject();
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.rotation.env.json");
            JsonArray phases = rotation["phases"].AsArray();
            ApplyPhase(phases[0]);
            IWebHost first = Compose(args);

            // Act
            (string Sql, string Export) afterPhase1 = ReadRotatedValues(first);
            ApplyPhase(phases[1]);
            (string Sql, string Export) afterPhase2 = ReadRotatedValues(first);
            first.Dispose();
            IWebHost second = Compose(args);
            (string Sql, string Export) afterPhase3 = ReadRotatedValues(second);

            // Assert
            AssertRotatedValues(expected["afterPhase1"], afterPhase1);
            AssertRotatedValues(expected["afterPhase2_sameHost"], afterPhase2);
            AssertRotatedValues(expected["afterPhase3_newHost"], afterPhase3);
            Assert.Equal(0, VaultProviderCount(GetConfiguration(second)));
            AssertNoVaultOrCredential();
            AssertNoOutboundRequests();
        }

        private static JsonObject EndpointGateCase(string testCase)
        {
            return BaselineTestData.Load("configuration/endpoint-gate.cases.json")["cases"].AsArray()
                .Single(c => c["testCase"].GetValue<string>() == testCase)
                .AsObject();
        }

        private static (string Sql, string Export) ReadRotatedValues(IWebHost host)
        {
            return (
                host.Services.GetRequiredService<IConfiguration>()["SqlServer:ConnectionString"],
                host.Services.GetRequiredService<IOptions<ExportJobConfiguration>>().Value.StorageAccountConnection);
        }

        private static void AssertRotatedValues(JsonNode expected, (string Sql, string Export) actual)
        {
            Assert.Equal(expected["IConfiguration[SqlServer:ConnectionString]"].GetValue<string>(), actual.Sql);
            Assert.Equal(expected["IOptions<ExportJobConfiguration>.Value.StorageAccountConnection"].GetValue<string>(), actual.Export);
        }

        private void ApplyPhase(JsonNode phase)
        {
            foreach (KeyValuePair<string, JsonNode> variable in phase["environment"].AsObject())
            {
                Environment.Set(variable.Key, variable.Value.GetValue<string>());
            }
        }
    }
}
