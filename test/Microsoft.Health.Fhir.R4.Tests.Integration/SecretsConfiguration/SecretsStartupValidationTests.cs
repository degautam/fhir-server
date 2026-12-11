// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Health.Fhir.Core.Features.Search.SemanticSearch;
using Microsoft.Health.Fhir.Core.Registration;
using Microsoft.Health.Fhir.CosmosDb.Core.Features.Storage;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Frozen cases for the endpoint gate and the startup validation of secret-backed and selection settings: the host is built
    /// (and, where the case says so, started) through the production composition and <c>Startup</c>, with SQL Server, Cosmos DB and
    /// Blob Storage substituted at their external boundaries.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.SecretsConfiguration)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class SecretsStartupValidationTests : SecretsConfigurationTestBase
    {
        private const string LocalBase = "configuration/local.base.env.json";

        [Fact]
        public void GivenAMalformedKeyVaultEndpoint_WhenComposingTheR4Host_ThenStartupFailsBeforeAnyVaultRequest()
        {
            // TC-R4WEB-014
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, LocalBase);
            BaselineTestData.ApplyEnvironmentSection(Environment, new JsonObject { ["set"] = EndpointGateCase("TC-R4WEB-014")["environment"].DeepClone() });
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault("inputs/vault/vault.v1.secrets.json");

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => Compose(args));

            // Assert
            AssertEndpointGateFailure(exception, StartupFailure("TC-R4WEB-014"), vault);
        }

        [Fact]
        public void GivenAWhitespaceKeyVaultEndpoint_WhenComposingTheR4Host_ThenStartupFailsInsteadOfSelectingTheLocalBranch()
        {
            // TC-R4WEB-015
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, LocalBase)
                .Concat(BaselineTestData.ReadStrings(EndpointGateCase("TC-R4WEB-015")["commandLine"]))
                .ToArray();
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault("inputs/vault/vault.v1.secrets.json");

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => Compose(args));

            // Assert
            AssertEndpointGateFailure(exception, StartupFailure("TC-R4WEB-015"), vault);
        }

        [Fact]
        public void GivenAnUnknownDataStore_WhenBuildingTheR4Host_ThenTheExistingValidationFails()
        {
            // TC-R4WEB-016
            // Arrange
            string[] args = ApplySelectionVariant("invalid-datastore");
            JsonNode acceptance = StartupFailure("TC-R4WEB-016");

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => Compose(args));

            // Assert
            AssertExactFailure(exception, acceptance);
            Assert.Equal(acceptance["vaultConfigurationProviders"].GetValue<int>(), VaultProviderCount(Composer.LastConfiguration));
            Assert.Empty(Composer.CosmosClientInitializer.ReceivedCalls());
            AssertNoVaultOrCredential();
            AssertNoOutboundRequests();
            AssertNoDisclosure(exception);
        }

        [Fact]
        public void GivenTheLegacyFhirSdkProviderValueInTheEnvironment_WhenBuildingTheR4Host_ThenTheExistingValidationFails()
        {
            // TC-R4WEB-017
            // Arrange
            string[] args = ApplySelectionVariant("legacy-fhirsdkprovider");
            JsonNode acceptance = StartupFailure("TC-R4WEB-017");

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => Compose(args));

            // Assert
            AssertExactFailure(exception, acceptance);
            Assert.Equal(acceptance["vaultConfigurationProviders"].GetValue<int>(), VaultProviderCount(Composer.LastConfiguration));
            AssertNoVaultOrCredential();
            AssertNoOutboundRequests();
            AssertNoDisclosure(exception);
        }

        [Fact]
        public async Task GivenSqlServerSelectedWithoutAConnectionString_WhenStartingTheR4Host_ThenStartupFailsNamingOnlyTheSetting()
        {
            // TC-R4WEB-018
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.missing-sql.env.json");

            // Act
            Exception exception = await BuildAndStartExpectingFailure(args);

            // Assert
            AssertMissingSqlSetting(exception, StartupFailure("TC-R4WEB-018"));
            AssertNoDisclosure(exception, "BASELINE-SENTINEL-LOCAL-EXPORT-V1", "BASELINE-SENTINEL-LOCAL-IMPORT-V1");
        }

        [Fact]
        public async Task GivenSqlServerSelectedWithAWhitespaceConnectionString_WhenStartingTheR4Host_ThenStartupFailsNamingOnlyTheSetting()
        {
            // TC-R4WEB-019
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.whitespace-sql.env.json");

            // Act
            Exception exception = await BuildAndStartExpectingFailure(args);

            // Assert
            AssertMissingSqlSetting(exception, StartupFailure("TC-R4WEB-019"));
            AssertNoDisclosure(exception, "BASELINE-SENTINEL-LOCAL-EXPORT-V1");
        }

        [Fact]
        public async Task GivenOnlySqlEnabledAndOtherConsumersDisabled_WhenStartingAndStoppingTheR4Host_ThenNoNewSecretOrExternalClientIsRequired()
        {
            // TC-R4WEB-021
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.disabled-consumers.env.json");
            JsonObject expected = ConditionalRequirement("TC-R4WEB-021");
            IWebHost host = Compose(args);

            // Act
            await host.StartAsync(TestContext.Current.CancellationToken);
            await host.StopAsync(TestContext.Current.CancellationToken);

            // Assert
            Assert.True(expected["hostStartedAndStopped"].GetValue<bool>());
            Assert.Equal(expected["registrations"]["IFhirRuntimeConfiguration"].GetValue<string>(), host.Services.GetRequiredService<IFhirRuntimeConfiguration>().GetType().Name);
            using (IServiceScope scope = host.Services.CreateScope())
            {
                Assert.Null(scope.ServiceProvider.GetService<IVectorSearchIndexer>());
                Assert.Null(scope.ServiceProvider.GetService<IEmbeddingClient>());
            }

            Assert.Equal(0, VaultProviderCount(GetConfiguration(host)));
            AssertNoVaultOrCredential();
            Assert.Null(host.Services.GetService<ICosmosClientInitializer>());
            Assert.Empty(Composer.CosmosClientInitializer.ReceivedCalls());
            AssertNoTelemetryExporters(host);
            AssertNoOutboundRequests();
            AssertNoErrorNames(null, expected["noErrorNamesAnyOf"]);
            AssertNoDisclosure(null);
        }

        [Fact]
        public async Task GivenCosmosDbSelectedWithoutASqlConnectionString_WhenStartingTheR4Host_ThenNoSqlSecretIsRequired()
        {
            // TC-R4WEB-022
            // Arrange
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, "configuration/local.cosmos-selected-no-sql.env.json");
            JsonObject expected = ConditionalRequirement("TC-R4WEB-022");
            IWebHost host = Compose(args);

            // Act
            await host.StartAsync(TestContext.Current.CancellationToken);

            // Assert
            Assert.False(expected["startupThrows"].GetValue<bool>());
            Assert.Equal(expected["registrations"]["IFhirRuntimeConfiguration"].GetValue<string>(), host.Services.GetRequiredService<IFhirRuntimeConfiguration>().GetType().Name);
            Assert.Contains(Composer.CosmosClientInitializer.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(ICosmosClientInitializer.CreateCosmosClient));
            Assert.Equal(0, VaultProviderCount(GetConfiguration(host)));
            AssertNoVaultOrCredential();
            AssertNoOutboundRequests();
            AssertNoErrorNames(null, expected["noErrorNamesAnyOf"]);
            await host.StopAsync(TestContext.Current.CancellationToken);
        }

        [Fact]
        public void GivenALowerCaseDataStoreSelection_WhenBuildingTheR4Host_ThenSqlServerIsSelectedAndBindsTheEnvironmentSecret()
        {
            // TC-R4WEB-034
            // Arrange
            string[] args = ApplySelectionVariant("datastore-casing");
            JsonObject expected = ConditionalRequirement("TC-R4WEB-034");

            // Act
            IWebHost host = Compose(args);

            // Assert
            IConfigurationRoot configuration = GetConfiguration(host);
            Assert.Equal(expected["registrations"]["IFhirRuntimeConfiguration"].GetValue<string>(), host.Services.GetRequiredService<IFhirRuntimeConfiguration>().GetType().Name);
            AssertConfigurationValues(configuration, expected["configuration"].AsObject());
            Assert.Equal(0, VaultProviderCount(configuration));
            AssertNoVaultOrCredential();
            AssertNoOutboundRequests();
        }

        private static JsonObject EndpointGateCase(string testCase)
        {
            return BaselineTestData.Load("configuration/endpoint-gate.cases.json")["cases"].AsArray()
                .Single(c => c["testCase"].GetValue<string>() == testCase)
                .AsObject();
        }

        private static JsonNode StartupFailure(string testCase)
        {
            return BaselineTestData.Load("expectations/configuration/startup-failures.expected.json")["cases"][testCase]["acceptance"];
        }

        private static JsonObject ConditionalRequirement(string testCase)
        {
            return BaselineTestData.Load("expectations/configuration/conditional-requirements.expected.json")[testCase].AsObject();
        }

        private static void AssertExactFailure(Exception exception, JsonNode acceptance)
        {
            Assert.True(acceptance["startupThrows"].GetValue<bool>());
            Assert.Contains(
                Flatten(exception),
                e => e.GetType().FullName == acceptance["exceptionType"].GetValue<string>() && e.Message == acceptance["exactMessage"].GetValue<string>());
        }

        private string[] ApplySelectionVariant(string variant)
        {
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, LocalBase);
            JsonObject variants = BaselineTestData.Load("configuration/local.selection-variants.env.json")["variants"].AsObject();
            BaselineTestData.ApplyEnvironmentSection(Environment, variants[variant]["environment"].AsObject());
            return args;
        }

        private void AssertEndpointGateFailure(Exception exception, JsonNode acceptance, SubstitutedKeyVault vault)
        {
            List<Exception> chain = Flatten(exception);
            Assert.True(acceptance["startupThrows"].GetValue<bool>());

            // Acceptance "eitherOf": a UriFormatException in the chain, or a message naming KeyVault:Endpoint.
            Assert.True(
                chain.Any(e => e is UriFormatException) || chain.Any(e => e.Message.Contains("KeyVault:Endpoint", StringComparison.Ordinal)),
                "Expected a UriFormatException or a message naming 'KeyVault:Endpoint' in the exception chain.");
            Assert.Equal(acceptance["vaultRequests"].GetValue<int>(), vault.Requests.Count);
            AssertNoVaultOrCredential();
            AssertNoOutboundRequests();
            AssertNoDisclosure(exception);
        }

        private void AssertMissingSqlSetting(Exception exception, JsonNode acceptance)
        {
            List<Exception> chain = Flatten(exception);
            Assert.True(acceptance["startupThrows"].GetValue<bool>());
            IReadOnlyList<string> names = BaselineTestData.ReadStrings(acceptance["messageInExceptionChainContainsAnyOf"]);
            Assert.Contains(chain, e => names.Any(name => e.Message.Contains(name, StringComparison.Ordinal)));
            Assert.Equal(acceptance["vaultConfigurationProviders"].GetValue<int>(), VaultProviderCount(Composer.LastConfiguration));
            Assert.Equal(acceptance["azureCredentialsConstructed"].GetValue<int>(), Composer.CredentialsConstructed);
            Assert.Equal(0, Composer.VaultClientsConstructed);
            AssertNoVaultOrCredential();
            AssertNoOutboundRequests();
        }

        private async Task<Exception> BuildAndStartExpectingFailure(string[] args)
        {
            try
            {
                IWebHost host = Compose(args);
                await host.StartAsync(TestContext.Current.CancellationToken);
            }
            catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
            {
                return ex;
            }

            Assert.Fail("The host started and could serve requests although the case requires a startup failure.");
            return null;
        }

        private void AssertNoErrorNames(Exception exception, JsonNode names)
        {
            IEnumerable<string> errors = Composer.Logs.Records.Where(r => r.StartsWith("Error", StringComparison.Ordinal) || r.StartsWith("Critical", StringComparison.Ordinal));
            if (exception != null)
            {
                errors = errors.Concat(Flatten(exception).Select(e => e.Message));
            }

            List<string> all = errors.ToList();
            foreach (string name in BaselineTestData.ReadStrings(names))
            {
                Assert.DoesNotContain(all, text => text.Contains(name, StringComparison.OrdinalIgnoreCase));
            }
        }
    }
}
