// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Web;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Frozen cases for the retained Azure branch (<c>KeyVault:Endpoint</c> configured). The production Key Vault configuration
    /// source and name mapping run unmodified; only the credential (substituted at the <see cref="IKeyVaultSecretClientFactory"/>
    /// seam) and the vault HTTP transport (<see cref="SubstitutedKeyVault"/>) are replaced, serving <c>testdata/inputs/vault</c>.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.SecretsConfiguration)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class AzureKeyVaultCompositionTests : SecretsConfigurationTestBase
    {
        private const string AzureBase = "configuration/azure.base.env.json";
        private const string VaultV1 = "inputs/vault/vault.v1.secrets.json";

        [Fact]
        public void GivenAKeyVaultEndpoint_WhenComposingTheR4Host_ThenVaultSecretsAreMappedAndTakePrecedence()
        {
            // TC-R4WEB-007
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, AzureBase);
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault(VaultV1);
            JsonObject expected = BaselineTestData.Load("expectations/configuration/azure.v1.expected.json");

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            AssertConfigurationValues(configuration, expected["configuration"].AsObject());
            AssertAbsentKeys(configuration, expected["absentKeys"]);
            AssertBoundOptions(host.Services, expected["boundOptions"].AsObject());

            JsonNode traffic = expected["vaultTraffic"];
            Assert.Equal(traffic["listOperations"].GetValue<int>(), vault.ListOperations);
            Assert.Equal(traffic["secretGetOperations"].GetValue<int>(), vault.SecretGetNames.Count);
            Assert.Equal(BaselineTestData.ReadStrings(traffic["secretGetNames"]).OrderBy(n => n, StringComparer.Ordinal), vault.SecretGetNames.OrderBy(n => n, StringComparer.Ordinal));
            foreach (string notFetched in BaselineTestData.ReadStrings(traffic["notFetched"]))
            {
                Assert.DoesNotContain(notFetched, vault.SecretGetNames);
            }

            AssertOnlyVaultHost(vault);
            Assert.Equal(1, VaultProviderCount(configuration));
            Assert.Equal(1, Composer.CredentialsConstructed);
            Assert.Equal(1, Composer.VaultClientsConstructed);
            AssertNoOutboundRequests();
            AssertNoDisclosure(null);
        }

        [Fact]
        public void GivenAKeyVaultEndpointAndTheDevelopmentAuthSource_WhenComposingTheR4Host_ThenOneVaultSourceSitsBetweenExpansionAndDevelopmentAuth()
        {
            // TC-R4WEB-008
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, AzureBase);
            BaselineTestData.ApplyEnvironmentSection(Environment, BaselineTestData.Load("configuration/local.dev-auth.env.json")["environment"].AsObject(), DevAuthPlaceholders());
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault("inputs/vault/vault.dev-auth.secrets.json");
            JsonObject expected = BaselineTestData.Load("expectations/configuration/provider-order.expected.json")["azure"].AsObject();
            JsonNode keyVault = expected["keyVault"];

            // Act
            IWebHost host = Compose(args);
            IConfigurationRoot configuration = GetConfiguration(host);
            int listOperationsAfterComposition = vault.ListOperations;
            string reread = configuration["SqlServer:ConnectionString"];

            // Assert
            AssertProviderOrder(configuration, expected);
            AssertConfigurationValues(configuration, expected["effectiveValues"].AsObject());
            Assert.NotNull(reread);

            var vaultUri = new Uri(keyVault["vaultUri"].GetValue<string>());
            Composer.KeyVaultClientFactory.Received(1).CreateCredential();
            Composer.KeyVaultClientFactory.Received(1).CreateSecretClient(vaultUri, Composer.Credential);

            // Credential kind, observed at the production credential seam: system-assigned managed identity (no client or resource ID).
            TokenCredential productionCredential = new KeyVaultSecretClientFactory().CreateCredential();
            Assert.IsType<ManagedIdentityCredential>(productionCredential);
            AssertSystemAssignedManagedIdentity(productionCredential);

            // No periodic reload: one list operation at composition and still one after configuration is read again.
            Assert.Equal(1, listOperationsAfterComposition);
            Assert.Equal(1, vault.ListOperations);
            AssertOnlyVaultHost(vault);
            AssertNoOutboundRequests();
        }

        [Fact]
        public void GivenVaultNameEdgesAndAnEmptyVault_WhenComposingTheR4Host_ThenMappingAndDisabledSecretsFollowTheExistingRules()
        {
            // TC-R4WEB-009
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, AzureBase);
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault(VaultV1);
            JsonObject expected = BaselineTestData.Load("expectations/configuration/azure.v1.expected.json");
            JsonObject emptyVault = expected["emptyVault"].AsObject();

            // Act
            IConfigurationRoot runA = GetConfiguration(Compose(args));
            int listBeforeB = vault.ListOperations;
            int getsBeforeB = vault.SecretGetNames.Count;
            vault.Serve(emptyVault["inputs"].GetValue<string>());
            IConfigurationRoot runB = GetConfiguration(Compose(args));

            // Assert
            JsonNode configurationA = expected["configuration"];
            foreach (string key in new[] { "Baseline:Nested:Triple:Key", "Baseline-Single-Dash", "CosmosDb:Host" })
            {
                Assert.Equal(configurationA[key].GetValue<string>(), runA[key]);
            }

            Assert.Null(runA["Baseline:Single:Dash"]);
            Assert.DoesNotContain("CosmosDb--Host", vault.SecretGetNames);

            Assert.Equal(emptyVault["listOperations"].GetValue<int>(), vault.ListOperations - listBeforeB);
            Assert.Equal(emptyVault["secretGetOperations"].GetValue<int>(), vault.SecretGetNames.Count - getsBeforeB);
            AssertConfigurationValues(runB, emptyVault["configuration"].AsObject());
            AssertOnlyVaultHost(vault);
            AssertNoOutboundRequests();
        }

        [Fact]
        public void GivenAJsonDictionaryVaultSecret_WhenComposingTheR4Host_ThenOnlyTheEnvironmentValueIsExpanded()
        {
            // TC-R4WEB-010
            // Arrange
            const string key = "FhirServer:CoreFeatures:Versioning:ResourceTypeOverrides";
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, AzureBase);
            Composer.UseSubstitutedVault(VaultV1);
            JsonObject expected = BaselineTestData.Load("expectations/configuration/azure.v1.expected.json");
            string vaultScalar = BaselineTestData.LoadVaultSecrets(VaultV1).Single(s => s.Name == "FhirServer--CoreFeatures--Versioning--ResourceTypeOverrides").Value;

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            Assert.Equal(vaultScalar, configuration[key]);
            AssertSectionChildren(configuration, expected["sectionChildren"].AsObject());
            AssertAbsentKeys(configuration, expected["absentKeys"]);
            AssertBoundOptions(
                host.Services,
                new JsonObject { ["IOptions<CoreFeatureConfiguration>.Value.Versioning.ResourceTypeOverrides"] = expected["boundOptions"]["IOptions<CoreFeatureConfiguration>.Value.Versioning.ResourceTypeOverrides"].DeepClone() });
            AssertNoOutboundRequests();
        }

        [Fact]
        public void GivenTheVaultDeniesListing_WhenComposingTheR4Host_ThenCompositionFailsWithoutFallback()
        {
            // TC-R4WEB-011
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, AzureBase);
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault(VaultV1);
            JsonNode failure = BaselineTestData.Load("inputs/vault/boundary-failures.json")["vaultListForbidden"];
            vault.ListFailure = ((HttpStatusCode)failure["httpStatus"].GetValue<int>(), failure["errorCode"].GetValue<string>(), failure["errorMessage"].GetValue<string>());

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => Compose(args));

            // Assert
            List<Exception> chain = Flatten(exception);
            RequestFailedException forbidden = Assert.Single(chain.OfType<RequestFailedException>());
            Assert.Equal(failure["httpStatus"].GetValue<int>(), forbidden.Status);
            Assert.Equal(1, vault.ListOperations);
            Assert.Empty(vault.SecretGetNames);
            AssertOnlyVaultHost(vault);
            AssertNoOutboundRequests();
            AssertNoDisclosure(exception);
        }

        [Fact]
        public void GivenTheManagedIdentityIsUnavailable_WhenComposingTheR4Host_ThenCompositionFailsWithoutAnotherCredential()
        {
            // TC-R4WEB-012
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, AzureBase);
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault(VaultV1);
            string message = BaselineTestData.Load("inputs/vault/boundary-failures.json")["credentialUnavailable"]["message"].GetValue<string>();
            Composer.Credential.GetTokenAsync(Arg.Any<TokenRequestContext>(), Arg.Any<CancellationToken>())
                .Returns<ValueTask<AccessToken>>(_ => throw new CredentialUnavailableException(message));
            Composer.Credential.GetToken(Arg.Any<TokenRequestContext>(), Arg.Any<CancellationToken>())
                .Returns<AccessToken>(_ => throw new CredentialUnavailableException(message));

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => Compose(args));

            // Assert
            Assert.Contains(Flatten(exception), e => e.Message == message);
            Assert.Equal(0, vault.ListOperations);
            Assert.Equal(1, Composer.CredentialsConstructed);
            AssertOnlyVaultHost(vault);
            AssertNoOutboundRequests();
            AssertNoDisclosure(exception);
        }

        [Fact]
        public void GivenTheLegacyFhirSdkProviderValueInTheVault_WhenBuildingTheR4Host_ThenStartupValidationRejectsIt()
        {
            // TC-R4WEB-013
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, AzureBase);
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault("inputs/vault/vault.legacy-fhirsdkprovider.secrets.json");
            JsonNode acceptance = StartupFailure("TC-R4WEB-013");

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => Compose(args));

            // Assert
            Assert.Contains(
                Flatten(exception),
                e => e.GetType().FullName == acceptance["exceptionType"].GetValue<string>() && e.Message == acceptance["exactMessage"].GetValue<string>());
            Assert.Equal(1, vault.ListOperations);
            Assert.Equal(2, vault.SecretGetNames.Count);
            AssertOnlyVaultHost(vault);
            AssertNoOutboundRequests();
        }

        [Fact]
        public void GivenANewVaultSecretVersion_WhenTheHostIsRestarted_ThenOnlyTheNewHostReadsIt()
        {
            // TC-R4WEB-024
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, AzureBase);
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault(VaultV1);
            JsonObject expected = BaselineTestData.Load("expectations/configuration/rotation.expected.json")["azure"].AsObject();
            IWebHost first = Compose(args);

            // Act
            string afterFirst = GetConfiguration(first)["SqlServer:ConnectionString"];
            int listAfterFirst = vault.ListOperations;
            vault.Serve("inputs/vault/vault.v2.secrets.json");
            string afterSwitch = GetConfiguration(first)["SqlServer:ConnectionString"];
            int listAfterSwitch = vault.ListOperations;
            first.Dispose();
            IWebHost second = Compose(args);
            string afterSecond = GetConfiguration(second)["SqlServer:ConnectionString"];

            // Assert
            AssertRotationStep(expected["afterFirstComposition_vaultV1"], afterFirst, listAfterFirst);
            AssertRotationStep(expected["afterVaultSwitchedToV2_sameHost"], afterSwitch, listAfterSwitch);
            AssertRotationStep(expected["afterSecondComposition_newHost"], afterSecond, vault.ListOperations);
            AssertOnlyVaultHost(vault);
            AssertNoOutboundRequests();
        }

        [Fact]
        public void GivenTheAzureBranchComposedFirst_WhenTheLocalBranchIsComposedNext_ThenNoVaultStateLeaksAndTheEnvironmentIsRestored()
        {
            // TC-R4WEB-025
            // Arrange (step 1: the environment snapshot is taken by the test base; tripwire counters start at zero)
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault(VaultV1);
            JsonObject azureExpected = BaselineTestData.Load("expectations/configuration/azure.v1.expected.json");
            JsonObject localExpected = BaselineTestData.Load("expectations/configuration/local.base.expected.json");

            // Act (step 2: Azure branch, then dispose and restore the environment)
            var azureEnvironment = new ProcessEnvironmentScope();
            string[] azureArgs = BaselineTestData.ApplyEnvironmentFile(azureEnvironment, AzureBase);
            IWebHost azureHost = Compose(azureArgs);
            IConfigurationRoot azureConfiguration = GetConfiguration(azureHost);
            AssertConfigurationValues(azureConfiguration, azureExpected["configuration"].AsObject());
            azureHost.Dispose();
            azureEnvironment.RestoreAndVerify();

            int factoryCallsBeforeLocal = Composer.KeyVaultClientFactory.ReceivedCalls().Count();
            int credentialCallsBeforeLocal = Composer.Credential.ReceivedCalls().Count();
            int vaultRequestsBeforeLocal = vault.Requests.Count;

            // Act (step 3: local branch in the same process)
            string[] localArgs = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.base.env.json");
            IWebHost localHost = Compose(localArgs);
            IConfigurationRoot localConfiguration = GetConfiguration(localHost);

            // Act (step 4: restore the environment)
            localHost.Dispose();
            Environment.RestoreAndVerify();

            // Assert
            AssertConfigurationValues(localConfiguration, localExpected["configuration"].AsObject());
            Assert.True(string.IsNullOrEmpty(localConfiguration["KeyVault:Endpoint"]));
            Assert.Equal(0, VaultProviderCount(localConfiguration));
            Assert.Equal(factoryCallsBeforeLocal, Composer.KeyVaultClientFactory.ReceivedCalls().Count());
            Assert.Equal(credentialCallsBeforeLocal, Composer.Credential.ReceivedCalls().Count());
            Assert.Equal(vaultRequestsBeforeLocal, vault.Requests.Count);
            Assert.Empty(ProcessEnvironmentScope.Differences(Environment.Snapshot, ProcessEnvironmentScope.Capture()));
            AssertNoOutboundRequests();
        }

        private static JsonNode StartupFailure(string testCase)
        {
            return BaselineTestData.Load("expectations/configuration/startup-failures.expected.json")["cases"][testCase]["acceptance"];
        }

        private static void AssertRotationStep(JsonNode expected, string sql, int listOperations)
        {
            Assert.Equal(expected["IConfiguration[SqlServer:ConnectionString]"].GetValue<string>(), sql);
            Assert.Equal(expected["vaultListOperationsTotal"].GetValue<int>(), listOperations);
        }

        private static void AssertOnlyVaultHost(SubstitutedKeyVault vault)
        {
            Assert.All(vault.Requests, request => Assert.Equal(R4HostComposer.BaselineVaultUri.Host, request.Host));
        }

        private static void AssertSystemAssignedManagedIdentity(TokenCredential credential)
        {
            // Azure.Identity keeps the identity on its internal client; reflection reads it without any token request.
            object client = credential.GetType().GetProperty("Client", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(credential);
            Assert.NotNull(client);
            object identityId = client.GetType().GetProperty("ManagedIdentityId", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(client);
            Assert.NotNull(identityId);
            object idType = identityId.GetType().GetField("_idType", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(identityId);
            Assert.Equal("SystemAssigned", idType?.ToString());
            Assert.Null(identityId.GetType().GetField("_userAssignedId", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(identityId));
        }
    }
}
