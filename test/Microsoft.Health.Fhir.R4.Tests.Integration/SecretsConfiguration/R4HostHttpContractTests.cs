// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Health.Fhir.Core.Features.Persistence;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Frozen in-process HTTP smoke/regression cases for the R4 host wiring affected by the secrets port. The host is started
    /// through the production composition with authentication and authorization enabled: the production JWT bearer handler validates
    /// runtime-minted tokens against the substituted identity discovery, and role-based authorization uses the committed
    /// <c>roles.json</c>. Only the data store, SQL boundary and identity discovery are substituted.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.SecretsConfiguration)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class R4HostHttpContractTests : SecretsConfigurationTestBase
    {
        private const string LocalHttpHost = "configuration/http-host.local.env.json";
        private static readonly Regex TokenPlaceholder = new("<(?<name>[a-z-]+)-jwt>", RegexOptions.Compiled);

        private readonly List<string> _mintedTokens = new();
        private readonly JsonObject _responses = BaselineTestData.Load("expectations/http/responses.expected.json");
        private IWebHost _startedHost;

        [Fact]
        public async Task GivenTheLocalSecretsBranch_WhenRequestingMetadataAnonymously_ThenTheR4CapabilityStatementIsReturned()
        {
            // TC-R4WEB-026
            // Arrange
            (IWebHost host, HttpClient client) = await StartHost(LocalHttpHost);

            // Act
            HttpResponseMessage response = await Send(client, "metadata");

            // Assert
            await AssertResponse(response, "metadata-200");
            Assert.Equal(0, VaultProviderCount(GetConfiguration(host)));
            AssertNoVaultOrCredential();
            AssertOnlyIdentityHost();
        }

        [Fact]
        public async Task GivenAnAccessTokenInTheQueryString_WhenRequestingMetadata_ThenTheRequestIsRejectedWithoutEchoingTheToken()
        {
            // TC-R4WEB-027
            // Arrange
            (_, HttpClient client) = await StartHost(LocalHttpHost);

            // Act
            HttpResponseMessage response = await Send(client, "metadata-token-in-query");

            // Assert
            string body = await AssertResponse(response, "token-in-query-400");
            Assert.All(_mintedTokens, token => Assert.DoesNotContain(token, body, StringComparison.Ordinal));
            Assert.All(_mintedTokens, token => Assert.DoesNotContain(Composer.Logs.Records, record => record.Contains(token, StringComparison.Ordinal)));
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertOnlyIdentityHost();
        }

        [Fact]
        public async Task GivenNoToken_WhenReadingAPatient_ThenTheBearerChallengeAndLoginOutcomeAreReturned()
        {
            // TC-R4WEB-028
            // Arrange
            (_, HttpClient client) = await StartHost(LocalHttpHost, "seed-data/patient-baseline-001.json");

            // Act
            HttpResponseMessage response = await Send(client, "patient-001-no-token");

            // Assert
            string body = await AssertResponse(response, "unauthorized-no-token-401");
            Assert.DoesNotContain("\"Patient\"", body, StringComparison.Ordinal);
            AssertNoDataStoreReads();
            AssertOnlyIdentityHost();
        }

        [Fact]
        public async Task GivenATokenForAnotherAudience_WhenReadingAPatient_ThenTheJwtBearerHandlerRejectsIt()
        {
            // TC-R4WEB-029
            // Arrange
            (_, HttpClient client) = await StartHost(LocalHttpHost, "seed-data/patient-baseline-001.json");

            // Act
            HttpResponseMessage response = await Send(client, "patient-001-wrong-audience");

            // Assert
            string body = await AssertResponse(response, "unauthorized-invalid-token-401");
            Assert.DoesNotContain("\"Patient\"", body, StringComparison.Ordinal);
            AssertNoDataStoreReads();
            AssertOnlyIdentityHost();
        }

        [Fact]
        public async Task GivenATokenExpiredBeyondTheClockSkew_WhenReadingAPatient_ThenTheJwtBearerHandlerRejectsIt()
        {
            // TC-R4WEB-030
            // Arrange
            (_, HttpClient client) = await StartHost(LocalHttpHost, "seed-data/patient-baseline-001.json");

            // Act
            HttpResponseMessage response = await Send(client, "patient-001-expired");

            // Assert
            await AssertResponse(response, "unauthorized-invalid-token-401");
            AssertNoDataStoreReads();
            AssertOnlyIdentityHost();
        }

        [Fact]
        public async Task GivenAnAuthenticatedCallerWithoutRoles_WhenReadingAPatient_ThenRoleBasedAuthorizationDeniesIt()
        {
            // TC-R4WEB-031
            // Arrange
            (_, HttpClient client) = await StartHost(LocalHttpHost, "seed-data/patient-baseline-001.json");

            // Act
            HttpResponseMessage response = await Send(client, "patient-001-no-roles");

            // Assert
            string body = await AssertResponse(response, "forbidden-no-roles-403");
            Assert.DoesNotContain("\"Patient\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Synthetic", body, StringComparison.Ordinal);
            AssertOnlyIdentityHost();
        }

        [Fact]
        public async Task GivenAGlobalReader_WhenReadingAPatient_ThenTheSeededPatientIsReturnedThroughTheFullAuthPipeline()
        {
            // TC-R4WEB-032
            // Arrange
            (IWebHost host, HttpClient client) = await StartHost(LocalHttpHost, "seed-data/patient-baseline-001.json");

            // Act
            HttpResponseMessage response = await Send(client, "patient-001-reader");

            // Assert
            await AssertResponse(response, "patient-001-200");
            AssertSingleRead("baseline-patient-001");
            AssertNoDataStoreWrites();
            Assert.Equal(0, VaultProviderCount(GetConfiguration(host)));
            AssertNoVaultOrCredential();
            AssertOnlyIdentityHost();
            AssertNoDisclosure(null);
        }

        [Fact]
        public async Task GivenTheSqlSecretFromTheVault_WhenReadingPatients_ThenTheHttpContractIsTheSameAsOnTheLocalBranch()
        {
            // TC-R4WEB-033
            // Arrange
            SubstitutedKeyVault vault = Composer.UseSubstitutedVault("inputs/vault/vault.http.secrets.json");
            string vaultSql = BaselineTestData.LoadVaultSecrets("inputs/vault/vault.http.secrets.json").Single(s => s.Name == "SqlServer--ConnectionString").Value;
            (IWebHost host, HttpClient client) = await StartHost(
                "configuration/http-host.azure.env.json",
                "seed-data/patient-baseline-001.json",
                "seed-data/patient-baseline-002.json");

            // Act
            HttpResponseMessage unauthenticated = await Send(client, "patient-001-no-token");
            string unauthenticatedBody = await AssertResponse(unauthenticated, "unauthorized-no-token-401");
            HttpResponseMessage reader = await Send(client, "patient-002-reader");

            // Assert
            string readerBody = await AssertResponse(reader, "patient-002-200");
            Assert.Equal(vaultSql, GetConfiguration(host)["SqlServer:ConnectionString"]);
            AssertSingleRead("baseline-patient-002");
            Assert.DoesNotContain("BASELINE-SENTINEL-KV-SQL-HTTP", unauthenticatedBody + readerBody, StringComparison.Ordinal);
            AssertNoDisclosure(null, "BASELINE-SENTINEL-KV-SQL-HTTP");
            Assert.All(vault.Requests, request => Assert.Equal(R4HostComposer.BaselineVaultUri.Host, request.Host));
            AssertOnlyIdentityHost();
        }

        private static JsonObject Fields(JsonNode resource, IEnumerable<string> names)
        {
            var result = new JsonObject();
            foreach (string name in names)
            {
                result[name] = resource[name]?.DeepClone();
            }

            return result;
        }

        private async Task<(IWebHost Host, HttpClient Client)> StartHost(string environmentFile, params string[] seedFiles)
        {
            string[] args = BaselineTestData.ApplyEnvironmentFile(Environment, environmentFile);
            foreach (string seed in seedFiles)
            {
                Composer.SeedPatient(seed);
            }

            IWebHost host = Compose(args);
            await host.StartAsync(TestContext.Current.CancellationToken);
            _startedHost = host;

            TestServer server = host.GetTestServer();
            server.BaseAddress = new Uri("https://localhost/");
            return (host, server.CreateClient());
        }

        private async Task<HttpResponseMessage> Send(HttpClient client, string requestKey)
        {
            JsonNode request = BaselineTestData.Load("inputs/http/requests.json")["requests"][requestKey];
            var message = new HttpRequestMessage(new HttpMethod(request["method"].GetValue<string>()), ResolveTokens(request["path"].GetValue<string>()));
            foreach (KeyValuePair<string, JsonNode> header in request["headers"].AsObject())
            {
                message.Headers.TryAddWithoutValidation(header.Key, ResolveTokens(header.Value.GetValue<string>()));
            }

            return await client.SendAsync(message, TestContext.Current.CancellationToken);
        }

        private string ResolveTokens(string text)
        {
            return TokenPlaceholder.Replace(text, match =>
            {
                string token = Composer.Identity.MintToken($"inputs/tokens/{match.Groups["name"].Value}.claims.json");
                _mintedTokens.Add(token);
                return token;
            });
        }

        /// <summary>
        /// Asserts a response against <c>expectations/http/responses.expected.json</c>; returns the body.
        /// </summary>
        private async Task<string> AssertResponse(HttpResponseMessage response, string responseKey)
        {
            JsonNode expected = _responses["responses"][responseKey];
            string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            Assert.Equal(expected["status"].GetValue<int>(), (int)response.StatusCode);

            if (expected["contentTypeMediaType"] is JsonValue mediaType)
            {
                Assert.Equal(mediaType.GetValue<string>(), response.Content.Headers.ContentType?.MediaType);
            }

            foreach (string absent in BaselineTestData.ReadStrings(expected["headersAbsent"]))
            {
                Assert.False(response.Headers.Contains(absent), $"Header '{absent}' must be absent.");
            }

            if (expected["wwwAuthenticate"] is JsonObject challenge)
            {
                List<string> bearer = response.Headers.WwwAuthenticate.Select(v => v.ToString()).Where(v => v.StartsWith("Bearer", StringComparison.Ordinal)).ToList();
                Assert.Equal(challenge["bearerChallengeCount"].GetValue<int>(), bearer.Count);
                string prefix = _responses[challenge["valueStartsWith"].GetValue<string>()].GetValue<string>();
                Assert.StartsWith(prefix, bearer[0], StringComparison.Ordinal);
            }

            if (expected["etag"] is JsonValue etag)
            {
                Assert.Equal(etag.GetValue<string>(), response.Headers.ETag?.ToString());
            }

            if (expected["bodyExactText"] is JsonValue exactText)
            {
                Assert.Equal(exactText.GetValue<string>(), body);
            }

            foreach (string forbidden in BaselineTestData.ReadStrings(expected["bodyMustNotContain"]))
            {
                // "<reader-jwt>" stands for the minted token itself.
                string text = TokenPlaceholder.IsMatch(forbidden) ? null : forbidden;
                if (text != null)
                {
                    Assert.DoesNotContain(text, body, StringComparison.Ordinal);
                }
            }

            switch (expected["body"])
            {
                case JsonObject subset:
                    JsonNode actual = JsonNode.Parse(body);
                    foreach (KeyValuePair<string, JsonNode> field in subset)
                    {
                        Assert.True(JsonNode.DeepEquals(field.Value, actual[field.Key]), $"Body field '{field.Key}' differs.");
                    }

                    break;
                case JsonValue file when file.GetValue<string>().StartsWith("expectations/http/operationoutcome", StringComparison.Ordinal):
                    AssertOperationOutcome(BaselineTestData.Load(file.GetValue<string>()), JsonNode.Parse(body));
                    break;
                case JsonValue file when file.GetValue<string>().StartsWith("seed-data/", StringComparison.Ordinal):
                    string[] compared = { "resourceType", "id", "active", "name", "gender", "birthDate" };
                    JsonObject seed = BaselineTestData.Load(file.GetValue<string>());
                    JsonNode patient = JsonNode.Parse(body);
                    Assert.True(JsonNode.DeepEquals(Fields(seed, compared), Fields(patient, compared)), "Patient body differs from the seed.");
                    Assert.Equal(seed["meta"]["versionId"].GetValue<string>(), patient["meta"]?["versionId"]?.GetValue<string>());
                    break;
            }

            return body;
        }

        private static void AssertOperationOutcome(JsonObject expected, JsonNode actual)
        {
            Assert.Equal(expected["resourceType"].GetValue<string>(), actual["resourceType"]?.GetValue<string>());
            Assert.False(string.IsNullOrEmpty(actual["id"]?.GetValue<string>()), "The OperationOutcome id (correlation id) must be present.");

            JsonArray expectedIssues = expected["issue"].AsArray();
            JsonArray actualIssues = actual["issue"].AsArray();
            Assert.Equal(expectedIssues.Count, actualIssues.Count);
            for (int i = 0; i < expectedIssues.Count; i++)
            {
                foreach (string field in new[] { "severity", "code", "diagnostics" })
                {
                    Assert.Equal(expectedIssues[i][field].GetValue<string>(), actualIssues[i][field]?.GetValue<string>());
                }
            }
        }

        private void AssertNoDataStoreReads()
        {
            Assert.DoesNotContain(Composer.DataStore.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(IFhirDataStore.GetAsync));
        }

        private void AssertNoDataStoreWrites()
        {
            Assert.DoesNotContain(
                Composer.DataStore.ReceivedCalls(),
                call => call.GetMethodInfo().Name is nameof(IFhirDataStore.UpsertAsync) or nameof(IFhirDataStore.MergeAsync) or nameof(IFhirDataStore.HardDeleteAsync));
        }

        private void AssertSingleRead(string id)
        {
            var reads = Composer.DataStore.ReceivedCalls().Where(call => call.GetMethodInfo().Name == nameof(IFhirDataStore.GetAsync)).ToList();
            var read = Assert.Single(reads);
            var key = Assert.IsType<ResourceKey>(read.GetArguments()[0]);
            Assert.Equal("Patient", key.ResourceType);
            Assert.Equal(id, key.Id);
        }

        private void AssertOnlyIdentityHost()
        {
            Assert.Empty(Composer.Identity.RequestsToOtherHosts);
            AssertNoTelemetryExporters(_startedHost);
            AssertNoOutboundRequests();
        }
    }
}
