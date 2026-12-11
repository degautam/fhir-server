// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ApplicationInsights.AspNetCore.Extensions;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Health.Fhir.Core.Features.Persistence;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Polly.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Post-migration verification of the frozen TC-KC section (task 005): Entra ID → Keycloak OIDC sign-in. One method per TC-KC case.
    /// The R4 host is composed through the production <c>Program.CreateWebHostBuilder</c> and <c>Startup</c> with TestServer (rule R1):
    /// configuration, the production JWT bearer handler, role-based authorization, SMART configuration, OIDC discovery and the AAD SMART
    /// proxy all run unmodified. Only the issuer is substituted (rule R2): <see cref="SubstitutedIdentityProvider"/> serves the realm's
    /// discovery document and JWKS in process and mints synthetic tokens with in-memory test keys (rule R10). SQL, Blob, Cosmos and
    /// (Azure branch only) Application Insights ingestion stay substituted as in <c>infra-decision-table.md</c>.
    /// Every check here is <b>mocked</b>; sign-in against a real Keycloak container is UNVERIFIED (validation.md #4).
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.KeycloakAuthentication)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class KeycloakAuthenticationPostMigrationTests : SecretsConfigurationTestBase
    {
        private const string LocalBaseFile = "configuration/azlocal.base.env.json";
        private const string AzureBaseFile = "configuration/azure.base.env.json";
        private const string RequestsFile = "inputs/http/requests.json";
        private const string ResponsesFile = "expectations/kc/http-responses.expected.json";
        private const string SmartConfigurationFile = "expectations/kc/smart-configuration.expected.json";
        private const string TripwireHostsFile = "expectations/host/outbound-tripwire.hosts.json";
        private const string KeycloakDiscoveryFile = "inputs/identity/openid-configuration.keycloak.json";
        private const string EntraDiscoveryFile = "inputs/identity/openid-configuration.entra.json";
        private const string Patient001File = "seed-data/patient-azlocal-001.json";
        private const string Patient002File = "seed-data/patient-azlocal-002.json";
        private const string SectionKey = "TC-KC";
        private const string AuthorityVariable = "FhirServer__Security__Authentication__Authority";
        private const string TokenPlaceholder = "<token:NAME>";

        private static readonly string[] EntraUrlPatternFragments = { "/oauth2/v2.0/", "/discovery/v2.0/keys" };

        private readonly AzureLocalTestData.SentinelValues _sentinels = new();
        private readonly ITelemetryChannel _applicationInsightsChannel = Substitute.For<ITelemetryChannel>();
        private readonly IApplicationIdProvider _applicationIdProvider = Substitute.For<IApplicationIdProvider>();
        private readonly JsonObject _responses = AzureLocalTestData.Load(ResponsesFile);
        private readonly List<string> _mintedTokens = new();

        [Fact]
        public async Task TcKc001_GivenTheAzureEntraConfiguration_WhenAnEntraReaderReadsAPatient_ThenThePatientIsReturned()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("entra", AuthorityOf(AzureBaseFile));
            HttpClient client = await StartHost(Environment, AzureBaseFile, issuer, Patient001File);

            // Act
            HttpResponseMessage response = await Send(client, "read-patient-001", issuer, "entra-reader");

            // Assert
            await AssertResponse(response, "patient-001-200");
            AssertSingleRead(Patient001File);
            AssertServedDiscoveryDocument(issuer, "entra", EntraDiscoveryFile);
            Assert.DoesNotContain(issuer.RequestedHosts, h => h.Equals(AuthorityOf(LocalBaseFile).Host, StringComparison.OrdinalIgnoreCase));
            AssertAzureBranch(issuer);
        }

        [Fact]
        public async Task TcKc002_GivenTheKeycloakConfiguration_WhenAKeycloakReaderReadsAPatient_ThenThePatientIsReturnedThroughRealmDiscoveryAndJwks()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer, Patient001File);

            // Act
            HttpResponseMessage response = await Send(client, "read-patient-001", issuer, "kc-reader");

            // Assert
            await AssertResponse(response, "patient-001-200");
            Assert.True(issuer.CountRequests(BehaviorPath("keycloak", "discovery")) >= 1, "The realm discovery document was not requested.");
            Assert.True(issuer.CountRequests(BehaviorPath("keycloak", "jwks")) >= 1, "The realm JWKS was not requested.");
            AssertServedDiscoveryDocument(issuer, "keycloak", KeycloakDiscoveryFile);
            AssertSingleRead(Patient001File);
            AssertLocalBranch(issuer);
        }

        [Fact]
        public async Task TcKc003_GivenNoToken_WhenReadingAPatient_ThenTheKeycloakChallengeAndLoginOutcomeAreReturned()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer);

            // Act
            HttpResponseMessage response = await Send(client, "read-patient-001-anonymous");

            // Assert
            await AssertResponse(response, "unauthorized-401-keycloak");
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertLocalBranch(issuer);
        }

        [Fact]
        public async Task TcKc004_GivenAKeycloakTokenForAnotherAudience_WhenReadingAPatient_ThenTheJwtBearerHandlerRejectsIt()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer);

            // Act
            HttpResponseMessage response = await Send(client, "read-patient-001", issuer, "kc-wrong-audience");

            // Assert
            await AssertResponse(response, "unauthorized-401-keycloak");
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertLocalBranch(issuer);
        }

        [Fact]
        public async Task TcKc005_GivenAKeycloakTokenExpiredBeyondTheClockSkew_WhenReadingAPatient_ThenTheJwtBearerHandlerRejectsIt()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer);

            // Act
            HttpResponseMessage response = await Send(client, "read-patient-001", issuer, "kc-expired");

            // Assert
            await AssertResponse(response, "unauthorized-401-keycloak");
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertLocalBranch(issuer);
        }

        [Fact]
        public async Task TcKc006_GivenAnEntraIssuedToken_WhenReadingAPatientOnTheKeycloakHost_ThenItIsRejectedWithoutContactingEntra()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer);

            // Act
            HttpResponseMessage response = await Send(client, "read-patient-001", issuer, "entra-reader-on-keycloak-host");

            // Assert
            await AssertResponse(response, "unauthorized-401-keycloak");
            string entraHost = AuthorityOf(AzureBaseFile).Host;
            Assert.DoesNotContain(issuer.RequestedHosts, h => h.Equals(entraHost, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(OutboundRequestTripwire.Instance.HttpRequests, r => string.Equals(r.Host, entraHost, StringComparison.OrdinalIgnoreCase));
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertLocalBranch(issuer);
        }

        [Fact]
        public async Task TcKc007_GivenATokenSignedByAnUnpublishedKey_WhenReadingAPatient_ThenTheJwtBearerHandlerRejectsIt()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer);

            // Act
            HttpResponseMessage response = await Send(client, "read-patient-001", issuer, "kc-unknown-signing-key");

            // Assert
            await AssertResponse(response, "unauthorized-401-keycloak");
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertLocalBranch(issuer);
        }

        [Fact]
        public async Task TcKc008_GivenAnAuthenticatedCallerWithoutRoles_WhenReadingAPatient_ThenRoleBasedAuthorizationDeniesItOnKeycloakAndEntra()
        {
            // Arrange (local run, in its own environment scope so the Azure twin starts from the original environment)
            var localEnvironment = new ProcessEnvironmentScope();
            string localBody;
            using (SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile)))
            {
                (IWebHost localHost, HttpClient localClient) = await StartUntrackedHost(localEnvironment, LocalBaseFile, issuer);
                try
                {
                    // Act
                    HttpResponseMessage response = await Send(localClient, "read-patient-001", issuer, "kc-no-roles");

                    // Assert (local run)
                    localBody = await AssertResponse(response, "forbidden-403");
                    Assert.Empty(Composer.DataStore.ReceivedCalls());
                    AssertLocalBranch(issuer);
                }
                finally
                {
                    localHost.Dispose();
                    localEnvironment.RestoreAndVerify();
                }
            }

            // Arrange (Azure twin)
            OutboundRequestTripwire.Instance.Reset();
            Composer.DataStore.ClearReceivedCalls();
            using SubstitutedIdentityProvider entra = new SubstitutedIdentityProvider().Serve("entra", AuthorityOf(AzureBaseFile));
            HttpClient azureClient = await StartHost(Environment, AzureBaseFile, entra);

            // Act (Azure twin)
            HttpResponseMessage twin = await Send(azureClient, "read-patient-001", entra, "entra-no-roles");

            // Assert (Azure twin: the same response)
            string twinBody = await AssertResponse(twin, "forbidden-403");
            Assert.Equal(StripVolatile(localBody), StripVolatile(twinBody));
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertAzureBranch(entra);
        }

        [Fact]
        public async Task TcKc009_GivenASingleStringRolesClaim_WhenReadingAPatient_ThenThePatientIsReturned()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer, Patient001File);

            // Act
            HttpResponseMessage response = await Send(client, "read-patient-001", issuer, "kc-reader-single-role-string");

            // Assert
            await AssertResponse(response, "patient-001-200");
            AssertSingleRead(Patient001File);
            AssertLocalBranch(issuer);
        }

        [Fact]
        public async Task TcKc010_GivenTheAadProxyDisabled_WhenRequestingSmartConfiguration_ThenTheKeycloakRealmEndpointsAreAdvertised()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer);

            // Act
            HttpResponseMessage response = await Send(client, "smart-configuration");

            // Assert
            string body = await AssertSmartConfiguration(response, "keycloak-proxy-disabled");
            foreach (string forbidden in new[] { "AadSmartOnFhirProxy", "/oauth2/v2.0/", "login.microsoftonline.com" })
            {
                Assert.DoesNotContain(forbidden, body, StringComparison.OrdinalIgnoreCase);
            }

            AssertServedDiscoveryDocument(issuer, "keycloak", KeycloakDiscoveryFile);
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertLocalBranch(issuer);
        }

        [Fact]
        public async Task TcKc011_GivenTheAzureAadProxyEnabled_WhenRequestingSmartConfiguration_ThenTheProxyEndpointsAndEntraIssuerAreAdvertised()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("entra", AuthorityOf(AzureBaseFile));
            HttpClient client = await StartHost(Environment, AzureBaseFile, issuer);

            // Act
            HttpResponseMessage response = await Send(client, "smart-configuration");

            // Assert
            await AssertSmartConfiguration(response, "entra-proxy-enabled");
            Assert.DoesNotContain(issuer.RequestedHosts, h => h.Equals(AuthorityOf(LocalBaseFile).Host, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(OutboundRequestTripwire.Instance.HttpRequests, r => string.Equals(r.Host, AuthorityOf(LocalBaseFile).Host, StringComparison.OrdinalIgnoreCase));
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertAzureBranch(issuer);
        }

        [Fact]
        public async Task TcKc012_GivenAMultiAudienceKeycloakToken_WhenReadingAUnicodePatient_ThenThePatientIsReturnedUnchanged()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer, Patient002File);

            // Act
            HttpResponseMessage response = await Send(client, "read-patient-002", issuer, "kc-reader-multi-audience");

            // Assert
            await AssertResponse(response, "patient-002-200");
            AssertSingleRead(Patient002File);
            AssertLocalBranch(issuer);
        }

        [Fact]
        public async Task TcKc013_GivenKeycloakDiscoveryIsUnavailable_WhenRequestingSmartConfiguration_ThenAServerErrorIsReturnedWithoutEntraUrls()
        {
            // The production retry policies run unchanged (the default HttpClient's transient-error policy, 5 retries, inside
            // OidcDiscoveryService's own policy, 3 retries); only their waits are virtualized, so one failed discovery does not take
            // about four minutes of wall-clock time and the TestServer client does not time out.
            using var retryWaits = new VirtualRetryWaits();

            // Arrange (local run)
            var localEnvironment = new ProcessEnvironmentScope();
            using (SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak-unavailable", AuthorityOf(LocalBaseFile)))
            {
                (IWebHost localHost, HttpClient localClient) = await StartUntrackedHost(localEnvironment, LocalBaseFile, issuer);
                try
                {
                    // Act
                    HttpResponseMessage response = await Send(localClient, "smart-configuration");

                    // Assert (local run)
                    string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                    Assert.InRange((int)response.StatusCode, 500, 599);
                    Assert.Contains(response.Content.Headers.ContentType?.MediaType, new[] { "application/fhir+json", "application/json" });
                    JsonNode outcome = JsonNode.Parse(body);
                    Assert.Equal("OperationOutcome", outcome["resourceType"]?.GetValue<string>());
                    Assert.Contains(outcome["issue"].AsArray(), issue => issue["severity"]?.GetValue<string>() == "error");

                    Assert.True(issuer.CountRequests(BehaviorPath("keycloak-unavailable", "discovery")) >= 1, "The realm discovery document was not requested.");

                    string headers = string.Join("\n", response.Headers.Concat(response.Content.Headers).Select(h => $"{h.Key}: {string.Join(",", h.Value)}"));
                    foreach (string fragment in EntraUrlPatternFragments)
                    {
                        Assert.DoesNotContain(fragment, body, StringComparison.OrdinalIgnoreCase);
                        Assert.DoesNotContain(fragment, headers, StringComparison.OrdinalIgnoreCase);
                    }

                    AssertLocalBranch(issuer);
                    TestContext.Current.TestOutputHelper?.WriteLine($"local run: {issuer.Requests.Count} discovery/JWKS requests, {retryWaits.Count} virtualized retry waits");
                }
                finally
                {
                    localHost.Dispose();
                    localEnvironment.RestoreAndVerify();
                }
            }

            // Arrange (Azure twin: Entra authority, discovery 503)
            OutboundRequestTripwire.Instance.Reset();
            Uri entraAuthority = AuthorityOf(AzureBaseFile);
            using SubstitutedIdentityProvider entra = new SubstitutedIdentityProvider().Serve("entra", entraAuthority, overrideStatus: 503);
            HttpClient azureClient = await StartHost(Environment, AzureBaseFile, entra);

            // Act (Azure twin)
            HttpResponseMessage twin = await Send(azureClient, "smart-configuration");

            // Assert (Azure twin: the Entra fallback stays as at the snapshot, 200 with the Entra-pattern URLs)
            Assert.Equal(HttpStatusCode.OK, twin.StatusCode);
            JsonNode twinBody = JsonNode.Parse(await twin.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            string authority = entraAuthority.AbsoluteUri.TrimEnd('/');
            Assert.Equal(authority + "/v2.0", twinBody["issuer"]?.GetValue<string>());
            Assert.Equal(authority + "/discovery/v2.0/keys", twinBody["jwks_uri"]?.GetValue<string>());
            Assert.True(entra.CountRequests(BehaviorPath("entra", "discovery")) >= 1, "The Entra discovery document was not requested.");
            AssertAzureBranch(entra);
        }

        [Fact]
        public async Task TcKc014_GivenTheAadProxyDisabled_WhenCallingTheProxyAuthorizeEndpoint_ThenItAnswers401WithoutAnyRequest()
        {
            // Arrange
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            HttpClient client = await StartHost(Environment, LocalBaseFile, issuer);
            int requestsBefore = issuer.Requests.Count;
            int outboundBefore = OutboundRequestTripwire.Instance.HttpRequests.Count;

            // Act
            HttpResponseMessage response = await Send(client, "aad-proxy-authorize");

            // Assert
            await AssertResponse(response, "aad-proxy-disabled-401");
            Assert.Null(response.Headers.Location);
            Assert.Equal(requestsBefore, issuer.Requests.Count);
            Assert.Equal(outboundBefore, OutboundRequestTripwire.Instance.HttpRequests.Count);
            Assert.Empty(Composer.DataStore.ReceivedCalls());
            AssertLocalBranch(issuer);
        }

        private static Uri AuthorityOf(string baseFile)
        {
            return new Uri(AzureLocalTestData.Load(baseFile)["environment"]["set"][AuthorityVariable].GetValue<string>());
        }

        private static string BehaviorPath(string behavior, string route)
        {
            return AzureLocalTestData.Load(SubstitutedIdentityProvider.BehaviorsFile)[behavior][route]["path"].GetValue<string>();
        }

        private static string StripVolatile(string operationOutcome)
        {
            // The correlation id and meta.lastUpdated differ per request by design; every other element must be the same.
            JsonObject outcome = JsonNode.Parse(operationOutcome).AsObject();
            outcome.Remove("id");
            outcome.Remove("meta");
            return outcome.ToJsonString();
        }

        private async Task<HttpClient> StartHost(ProcessEnvironmentScope environment, string baseFile, SubstitutedIdentityProvider issuer, params string[] seedFiles)
        {
            (IWebHost host, HttpClient client) = await StartUntrackedHost(environment, baseFile, issuer, seedFiles);
            Track(host);
            return client;
        }

        /// <summary>
        /// Applies the base file (rule R6), seeds the data-store substitute, composes the host through the production builder with the issuer
        /// substituted, and starts it on TestServer at <c>http://localhost/</c> (the base address of <c>requests.json</c>).
        /// </summary>
        private async Task<(IWebHost Host, HttpClient Client)> StartUntrackedHost(ProcessEnvironmentScope environment, string baseFile, SubstitutedIdentityProvider issuer, params string[] seedFiles)
        {
            string[] args = AzureLocalTestData.ApplyBaseFile(environment, baseFile, _sentinels);
            foreach (string seed in seedFiles)
            {
                Composer.SeedPatientFromPath(AzureLocalTestData.PathOf(seed));
            }

            // Issuer boundary: every IHttpClientFactory client (OIDC discovery, AAD proxy) and the JWT bearer back channel of the composed
            // host reach only the substituted issuer, through the composer's identity-boundary handler.
            Composer.IdentityBoundary = issuer.Handle;
            IWebHost host = Composer.CreateBuilder(args).ConfigureTestServices(SubstituteBoundaries).Build();
            try
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
            }
            catch
            {
                host.Dispose();
                throw;
            }

            TestServer server = host.GetTestServer();
            server.BaseAddress = new Uri("http://localhost/");
            return (host, server.CreateClient());
        }

        private void SubstituteBoundaries(IServiceCollection services)
        {
            // Application Insights ingestion boundary (Azure branch only, infra-decision-table.md): the channel and the application-id
            // lookup (a profile query to the ingestion endpoint) are substituted, and the SDK's live-metrics and Azure instance-metadata
            // clients, which have no transport seam, are switched off. Delivery is UNVERIFIED.
            if (services.Any(d => d.ServiceType == typeof(ITelemetryChannel)))
            {
                services.RemoveAll<ITelemetryChannel>();
                services.AddSingleton(_applicationInsightsChannel);
                services.RemoveAll<IApplicationIdProvider>();
                services.AddSingleton(_applicationIdProvider);
                services.PostConfigure<ApplicationInsightsServiceOptions>(options =>
                {
                    options.EnableQuickPulseMetricStream = false;
                    options.EnableAzureInstanceMetadataTelemetryModule = false;
                });
            }
        }

        private async Task<HttpResponseMessage> Send(HttpClient client, string requestKey, SubstitutedIdentityProvider issuer = null, string tokenName = null)
        {
            JsonNode request = AzureLocalTestData.Load(RequestsFile)["requests"][requestKey];
            var message = new HttpRequestMessage(new HttpMethod(request["method"].GetValue<string>()), request["path"].GetValue<string>().TrimStart('/'));
            foreach (KeyValuePair<string, JsonNode> header in request["headers"].AsObject())
            {
                string value = header.Value.GetValue<string>();
                if (value.Contains(TokenPlaceholder, StringComparison.Ordinal))
                {
                    // The token goes only into the header, never into the URL (requests.json).
                    Assert.NotNull(issuer);
                    Assert.NotNull(tokenName);
                    string token = issuer.MintToken(tokenName);
                    _mintedTokens.Add(token);
                    value = value.Replace(TokenPlaceholder, token, StringComparison.Ordinal);
                }

                message.Headers.TryAddWithoutValidation(header.Key, value);
            }

            return await client.SendAsync(message, TestContext.Current.CancellationToken);
        }

        /// <summary>
        /// Asserts <c>responses.&lt;key&gt;</c> of <c>http-responses.expected.json</c>; returns the body.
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

            if (expected["etag"] is JsonValue etag)
            {
                Assert.Equal(etag.GetValue<string>(), response.Headers.ETag?.ToString());
            }

            foreach (string absent in AzureLocalTestData.ReadStrings(expected["headersAbsent"]))
            {
                Assert.False(response.Headers.Contains(absent), $"Header '{absent}' must be absent.");
            }

            if (expected["wwwAuthenticate"] is JsonObject challenge)
            {
                List<string> bearer = response.Headers.WwwAuthenticate.Select(v => v.ToString()).Where(v => v.StartsWith("Bearer", StringComparison.Ordinal)).ToList();
                Assert.Equal(challenge["bearerChallengeCount"].GetValue<int>(), bearer.Count);
                string[] prefixPath = challenge["valueStartsWith"].GetValue<string>().Split('.');
                string prefix = _responses[prefixPath[0]][prefixPath[1]].GetValue<string>();
                Assert.StartsWith(prefix, bearer[0], StringComparison.Ordinal);
            }

            if (expected["body"] is JsonValue file)
            {
                string reference = file.GetValue<string>();
                if (reference.StartsWith("seed-data/", StringComparison.Ordinal))
                {
                    AssertPatient(AzureLocalTestData.Load(reference), JsonNode.Parse(body));
                }
                else
                {
                    AssertOperationOutcome(AzureLocalTestData.Load(reference), JsonNode.Parse(body));
                }
            }

            // No minted token is ever echoed in a response.
            Assert.All(MintedTokens(), token => Assert.DoesNotContain(token, body, StringComparison.Ordinal));
            return body;
        }

        /// <summary>
        /// Asserts the named entry of <c>smart-configuration.expected.json</c>: status, the listed properties and the required array members.
        /// </summary>
        private static async Task<string> AssertSmartConfiguration(HttpResponseMessage response, string key)
        {
            JsonNode expected = AzureLocalTestData.Load(SmartConfigurationFile)[key];
            string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(expected["status"].GetValue<int>(), (int)response.StatusCode);

            JsonNode actual = JsonNode.Parse(body);
            foreach (KeyValuePair<string, JsonNode> property in expected["properties"].AsObject())
            {
                Assert.Equal(property.Value.GetValue<string>(), actual[property.Key]?.GetValue<string>());
            }

            if (expected["arraysMustContain"] is JsonObject arrays)
            {
                foreach (KeyValuePair<string, JsonNode> array in arrays)
                {
                    IReadOnlyList<string> values = AzureLocalTestData.ReadStrings(actual[array.Key]);
                    foreach (string value in AzureLocalTestData.ReadStrings(array.Value))
                    {
                        Assert.Contains(value, values);
                    }
                }
            }

            return body;
        }

        private static void AssertPatient(JsonObject seed, JsonNode patient)
        {
            foreach (string field in new[] { "resourceType", "id", "active", "name", "gender", "birthDate" })
            {
                Assert.True(JsonNode.DeepEquals(seed[field], patient[field]), $"Patient field '{field}' differs from the seed.");
            }

            Assert.Equal(seed["meta"]["versionId"].GetValue<string>(), patient["meta"]?["versionId"]?.GetValue<string>());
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

        private void AssertSingleRead(string seedFile)
        {
            string id = AzureLocalTestData.Load(seedFile)["id"].GetValue<string>();
            var reads = Composer.DataStore.ReceivedCalls().Where(call => call.GetMethodInfo().Name == nameof(IFhirDataStore.GetAsync)).ToList();
            var read = Assert.Single(reads);
            var key = Assert.IsType<ResourceKey>(read.GetArguments()[0]);
            Assert.Equal("Patient", key.ResourceType);
            Assert.Equal(id, key.Id);
        }

        /// <summary>
        /// When discovery was requested, the substitute served exactly the frozen discovery document of <paramref name="behavior"/>.
        /// </summary>
        private static void AssertServedDiscoveryDocument(SubstitutedIdentityProvider issuer, string behavior, string documentFile)
        {
            JsonObject definition = AzureLocalTestData.Load(SubstitutedIdentityProvider.BehaviorsFile)[behavior]["discovery"].AsObject();
            Assert.Equal(documentFile, definition["body"].GetValue<string>());
            Assert.True(issuer.CountRequests(definition["path"].GetValue<string>()) >= 1, $"The '{behavior}' discovery document was not requested.");
        }

        /// <summary>
        /// Local-branch tripwires (rules R3, R4, R5): only the allowed TC-KC issuer host was requested, and only through the substitute;
        /// no forbidden host (Azure, Entra, IMDS) was observed anywhere; no real outbound request or SQL open; no Azure credential or vault
        /// client was constructed; no Azure identity environment probe is configured; no token or sentinel was disclosed.
        /// </summary>
        private void AssertLocalBranch(SubstitutedIdentityProvider issuer)
        {
            JsonObject tripwire = AzureLocalTestData.Load(TripwireHostsFile);
            IReadOnlyList<string> allowed = AzureLocalTestData.ReadStrings(tripwire["allowedOnAzureLocalPaths"][SectionKey]);

            Assert.Empty(issuer.Violations);
            Assert.All(issuer.RequestedHosts, host => Assert.Contains(host, allowed, StringComparer.OrdinalIgnoreCase));
            AssertNoForbiddenHosts(issuer, tripwire["forbiddenOnAzureLocalPaths"].AsObject());
            AssertNoOutboundRequests();
            Assert.Empty(Composer.Identity.Requests);
            AssertNoVaultOrCredential(Composer.LastConfiguration);

            foreach (string probe in AzureLocalTestData.ReadStrings(tripwire["forbiddenOnAzureLocalPaths"]["environmentProbes"]))
            {
                Assert.Null(Composer.LastConfiguration[probe]);
            }

            AssertNoDisclosure(null, MintedTokens().Concat(_sentinels.All).ToArray());
            TestContext.Current.TestOutputHelper?.WriteLine($"substituted issuer received: {string.Join(", ", issuer.Requests.Distinct())}");
        }

        /// <summary>
        /// Azure-branch tripwires (rule R3): only the Azure allowed hosts were requested, and only through the substitutes; no real
        /// outbound request or SQL open; no token was disclosed.
        /// </summary>
        private void AssertAzureBranch(SubstitutedIdentityProvider issuer)
        {
            IReadOnlyList<string> allowed = AzureLocalTestData.ReadStrings(AzureLocalTestData.Load(TripwireHostsFile)["allowedOnAzurePaths"]["all"])
                .Select(entry => entry.Split(' ')[0])
                .ToList();

            Assert.Empty(issuer.Violations);
            Assert.All(issuer.RequestedHosts, host => Assert.Contains(host, allowed, StringComparer.OrdinalIgnoreCase));
            AssertNoOutboundRequests();
            Assert.Empty(Composer.Identity.Requests);
            AssertNoDisclosure(null, MintedTokens().ToArray());
            TestContext.Current.TestOutputHelper?.WriteLine($"substituted issuer received: {string.Join(", ", issuer.Requests.Distinct())}");
        }

        private void AssertNoForbiddenHosts(SubstitutedIdentityProvider issuer, JsonObject forbidden)
        {
            IReadOnlyList<string> exactHosts = AzureLocalTestData.ReadStrings(forbidden["exactHosts"]);
            IReadOnlyList<string> suffixes = AzureLocalTestData.ReadStrings(forbidden["suffixes"]);
            IEnumerable<string> observed = issuer.RequestedHosts
                .Concat(OutboundRequestTripwire.Instance.HttpRequests.Select(r => r.Host))
                .Concat(Composer.Identity.Requests.Select(r => r.Split(' ')[1].Split('/')[0]))
                .Where(h => !string.IsNullOrEmpty(h));

            foreach (string host in observed)
            {
                Assert.DoesNotContain(exactHosts, e => string.Equals(e, host, StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(suffixes, s => string.Equals(host, s, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + s, StringComparison.OrdinalIgnoreCase));
            }
        }

        private List<string> MintedTokens()
        {
            // Every token minted in this test, across all issuer substitutes; tokens are only kept in memory.
            return _mintedTokens;
        }

        /// <summary>
        /// Replaces the waits of Polly's retry policies through Polly's documented test seam (<see cref="SystemClock.SleepAsync"/>) with
        /// immediate completion, and records the requested waits. Retry counts, conditions and outcomes stay those of the production
        /// policies. The previous clock is restored on disposal. Used only by TC-KC-013 (discovery outage).
        /// </summary>
        private sealed class VirtualRetryWaits : IDisposable
        {
            private readonly Func<TimeSpan, CancellationToken, Task> _previous;
            private readonly ConcurrentQueue<TimeSpan> _waits = new();

            public VirtualRetryWaits()
            {
                _previous = SystemClock.SleepAsync;
                SystemClock.SleepAsync = (wait, cancellationToken) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _waits.Enqueue(wait);
                    return Task.CompletedTask;
                };
            }

            public int Count => _waits.Count;

            public void Dispose()
            {
                SystemClock.SleepAsync = _previous;
            }
        }
    }
}
