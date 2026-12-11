// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Azure.Core;
using Azure.Storage.Blobs;
using Microsoft.ApplicationInsights.AspNetCore.Extensions;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.ExportDestinationClient;
using Microsoft.Health.Fhir.Core.Features.Persistence;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration;
using Microsoft.Health.SqlServer;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Post-migration verification of the frozen TC-MI section (task 007): managed identity → Keycloak service account (task 006). One method
    /// per TC-MI case. The R4 host is composed through the production <c>Program.CreateWebHostBuilder</c> and <c>Startup</c> (rule R1):
    /// configuration, <c>Startup.AddServiceCredentials</c>, <c>ServiceIdentityOptions</c>, the DI registrations and the production
    /// <c>KeycloakServiceAccountTokenCredential</c> / <c>KeycloakServiceAccountAccessTokenProvider</c> with their production
    /// <c>IHttpClientFactory</c> client run unmodified. Only external boundaries are substituted (rule R2): the Keycloak token endpoint
    /// (<see cref="SubstitutedTokenEndpoint"/>, the primary handler of every factory client), the projected service-account token file
    /// (<see cref="MountedFiles"/>, a synthetic temporary file), the realm's discovery/JWKS for TC-MI-005, and SQL, Blob, Cosmos and
    /// (Azure twin) Application Insights ingestion as in <c>infra-decision-table.md</c>. Credential construction is observed at the DI seam
    /// (<see cref="CredentialConstructionRecorder"/>, rule R4); IMDS and Azure hosts are watched process-wide (rule R3).
    /// Every check here is <b>mocked</b>; a token exchange with a real Keycloak container is UNVERIFIED (validation.md #4).
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.ServiceCredentials)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class ServiceCredentialsPostMigrationTests : SecretsConfigurationTestBase
    {
        private const string OverlaysFile = "configuration/mi.overlays.json";
        private const string FailuresFile = "expectations/mi/failures.expected.json";
        private const string InventoryFile = "expectations/mi/credential-inventory.json";
        private const string TripwireHostsFile = "expectations/host/outbound-tripwire.hosts.json";
        private const string RequestsFile = "inputs/http/requests.json";
        private const string ResponsesFile = "expectations/kc/http-responses.expected.json";
        private const string Patient001File = "seed-data/patient-azlocal-001.json";
        private const string LocalBaseFile = "configuration/azlocal.base.env.json";
        private const string SectionKey = "TC-MI";
        private const string TokenFile = "sa-token";
        private const string MissingTokenFile = "sa-token-missing";
        private const string TokenPlaceholder = "<token:NAME>";
        private const string AuthorityVariable = "FhirServer__Security__Authentication__Authority";
        private const string ClientIdVariable = "IDENTITY_CLIENT_ID";

        // Production type names the frozen cases name (test-cases.md TC-MI-001/009, credential-inventory.json).
        private const string AzureAccessTokenProviderType = "Microsoft.Health.Fhir.Core.Features.Operations.AzureAccessTokenProvider";
        private const string DefaultAzureCredentialType = "Azure.Identity.DefaultAzureCredential";
        private const string ManagedIdentityCredentialType = "Azure.Identity.ManagedIdentityCredential";

        // TC-MI section header: "Downstream resource URI used for acquisition".
        private static readonly Uri DownstreamResource = new("https://fhir-downstream.baseline.test");

        private readonly AzureLocalTestData.SentinelValues _sentinels = new();
        private readonly ITelemetryChannel _applicationInsightsChannel = Substitute.For<ITelemetryChannel>();
        private readonly IApplicationIdProvider _applicationIdProvider = Substitute.For<IApplicationIdProvider>();
        private readonly ComposedServiceRecorder _composed = new();

        [Fact]
        public void TcMi001_GivenTheAzureConfiguration_WhenResolvingServiceCredentials_ThenTheManagedIdentityRegistrationsAreUnchanged()
        {
            // Arrange
            using var recorder = new CredentialConstructionRecorder();
            IWebHost host = ComposeHost("azure-default", boundary: null, recorder);

            // Act
            using IServiceScope scope = host.Services.CreateScope();
            IAccessTokenProvider provider = scope.ServiceProvider.GetRequiredService<IAccessTokenProvider>();
            TokenCredential credential = scope.ServiceProvider.GetRequiredService<TokenCredential>();

            // Assert: the types of the frozen baseline (existing behavior).
            Assert.Equal(AzureAccessTokenProviderType, provider.GetType().FullName);
            Assert.Equal(DefaultAzureCredentialType, credential.GetType().FullName);
            Assert.Equal(ManagedIdentityCredentialType, provider.TokenCredential?.GetType().FullName);

            // The seam saw exactly these constructions; no Azure Local credential is registered on the Azure path.
            Assert.Contains(recorder.Constructed, i => i.GetType().FullName == AzureAccessTokenProviderType);
            Assert.Equal(2, recorder.AzureIdentityCredentials.Count);
            Assert.DoesNotContain(_composed.Services, d => ComposedServiceRecorder.ImplementationTypeNames(d).Any(n => n.Contains("Keycloak", StringComparison.Ordinal)));
            Assert.DoesNotContain(_composed.Services, d => d.ServiceType == typeof(ServiceIdentityOptions));

            // Negative: construction only, no token request and no outbound request.
            Assert.Empty(recorder.AzureIdentityEvents);
            AssertNoOutboundRequests();
            Assert.Empty(Composer.Identity.Requests);
            AssertNoDisclosure(null, _sentinels.All.ToArray());
            Log($"TC-MI-001: IAccessTokenProvider={provider.GetType().Name} (credential {provider.TokenCredential.GetType().Name}), TokenCredential={credential.GetType().Name}; seam constructions={recorder.Constructed.Count}, wrapped descriptors={recorder.WrappedDescriptors}");
        }

        [Fact]
        public async Task TcMi002_GivenTheAzureLocalIdentity_WhenGettingAnAccessTokenForAResource_ThenTheServiceAccountTokenIsExchangedAtKeycloak()
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            using var recorder = new CredentialConstructionRecorder();
            SubstitutedTokenEndpoint endpoint = new SubstitutedTokenEndpoint(_sentinels).Serve("success");
            IWebHost host = ComposeHost("local-identity", endpoint.Handle, recorder);
            using IServiceScope scope = host.Services.CreateScope();
            IAccessTokenProvider provider = scope.ServiceProvider.GetRequiredService<IAccessTokenProvider>();

            // Act
            string token = await provider.GetAccessTokenForResourceAsync(DownstreamResource, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(endpoint.AccessTokenOf("success"), token);
            SubstitutedTokenEndpoint.TokenEndpointRequest request = Assert.Single(endpoint.Requests);
            AssertTokenRequest(request, files.ContentOf(TokenFile));
            AssertLocalBranch(endpoint, recorder, files, null, token);
        }

        [Fact]
        public async Task TcMi003_GivenARotatedServiceAccountToken_WhenANewAccessTokenIsNeeded_ThenTheFileIsReadAgain()
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            using var recorder = new CredentialConstructionRecorder();
            SubstitutedTokenEndpoint endpoint = new SubstitutedTokenEndpoint(_sentinels).Serve("success-lowercase-type-short-lived");
            IWebHost host = ComposeHost("local-identity", endpoint.Handle, recorder);
            using IServiceScope scope = host.Services.CreateScope();
            IAccessTokenProvider provider = scope.ServiceProvider.GetRequiredService<IAccessTokenProvider>();
            string original = files.ContentOf(TokenFile);

            // Act
            string first = await provider.GetAccessTokenForResourceAsync(DownstreamResource, TestContext.Current.CancellationToken);
            string rotated = files.Overwrite(TokenFile, AzureLocalTestData.Load(MountedFiles.MountedFilesFile)["files"][TokenFile]["rotation"].GetValue<string>().Split('\'')[1]);
            await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            string second = await provider.GetAccessTokenForResourceAsync(DownstreamResource, TestContext.Current.CancellationToken);

            // Assert
            string expected = endpoint.AccessTokenOf("success-lowercase-type-short-lived");
            Assert.Equal(expected, first);
            Assert.Equal(expected, second);
            Assert.NotEqual(original, rotated);
            Assert.Equal(2, endpoint.Requests.Count);
            AssertTokenRequest(endpoint.Requests[0], original);
            AssertTokenRequest(endpoint.Requests[1], rotated);
            Assert.NotEqual(original, endpoint.Requests[1].Form["client_assertion"]);
            AssertLocalBranch(endpoint, recorder, files, null, first);
        }

        [Theory]
        [InlineData("local-identity-missing-endpoint")]
        [InlineData("local-identity-missing-client-id")]
        public void TcMi004_GivenPartialIdentitySettings_WhenComposingTheHost_ThenStartupFailsNamingTheMissingSetting(string overlay)
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            using var recorder = new CredentialConstructionRecorder();
            SubstitutedTokenEndpoint endpoint = new SubstitutedTokenEndpoint(_sentinels).Serve("success");
            JsonObject expected = AzureLocalTestData.Load(FailuresFile)["startupFailures"][overlay].AsObject();

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => ComposeHost(overlay, endpoint.Handle, recorder));

            // Assert: the precondition held (the token file exists), and the startup failure names each missing setting, never a value.
            Assert.True(System.IO.File.Exists(files.PathOf(TokenFile)), "Precondition: the temporary token file exists.");
            List<string> messages = Flatten(exception).Select(e => e.Message).ToList();
            string typeName = expected["exceptionType"].GetValue<string>();
            IReadOnlyList<string> mustContain = AzureLocalTestData.ReadStrings(expected["messageMustContain"]);
            Exception failure = Flatten(exception).FirstOrDefault(e => e.GetType().FullName == typeName && mustContain.All(m => e.Message.Contains(m, StringComparison.Ordinal)));
            Assert.True(failure != null, $"No {typeName} naming {string.Join(", ", mustContain)} in the exception chain: {string.Join(" | ", Flatten(exception).Select(e => e.GetType().FullName))}");
            foreach (string forbidden in AzureLocalTestData.ReadStrings(expected["messageMustNotContain"]))
            {
                Assert.DoesNotContain(messages, m => m.Contains(forbidden, StringComparison.Ordinal));
            }

            // Negative: no host was built, so no credential was constructed; no request was made; nothing was disclosed.
            Assert.Empty(recorder.Constructed);
            Assert.Empty(recorder.AzureIdentityEvents);
            Assert.Empty(endpoint.Requests);
            Assert.Empty(endpoint.Violations);
            AssertNoOutboundRequests();
            AssertNoVaultOrCredential();
            AssertNoDisclosure(exception, Secrets(endpoint, files).ToArray());
            Log($"TC-MI-004 {overlay}: {failure.GetType().FullName}: {failure.Message}");
        }

        [Fact]
        public async Task TcMi005_GivenAzureLocalWithoutWorkloadIdentity_WhenServingAnAuthenticatedRead_ThenNoAzureCredentialIsConstructed()
        {
            // Arrange
            using var recorder = new CredentialConstructionRecorder();
            using SubstitutedIdentityProvider issuer = new SubstitutedIdentityProvider().Serve("keycloak", AuthorityOf(LocalBaseFile));
            Composer.SeedPatientFromPath(AzureLocalTestData.PathOf(Patient001File));
            IWebHost host = ComposeHost("local-no-identity", issuer.Handle, recorder);
            await host.StartAsync(TestContext.Current.CancellationToken);
            TestServer server = host.GetTestServer();
            server.BaseAddress = new Uri("http://localhost/");
            string token = issuer.MintToken("kc-reader");

            // Act
            HttpResponseMessage response = await Send(server.CreateClient(), "read-patient-001", token);

            // Assert: the frozen read response.
            JsonNode expected = AzureLocalTestData.Load(ResponsesFile)["responses"]["patient-001-200"];
            string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(expected["status"].GetValue<int>(), (int)response.StatusCode);
            Assert.Equal(expected["contentTypeMediaType"].GetValue<string>(), response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(expected["etag"].GetValue<string>(), response.Headers.ETag?.ToString());
            foreach (string absent in AzureLocalTestData.ReadStrings(expected["headersAbsent"]))
            {
                Assert.False(response.Headers.Contains(absent), $"Header '{absent}' must be absent.");
            }

            JsonObject seed = AzureLocalTestData.Load(Patient001File);
            JsonNode patient = JsonNode.Parse(body);
            foreach (string field in new[] { "resourceType", "id", "active", "name", "gender", "birthDate" })
            {
                Assert.True(JsonNode.DeepEquals(seed[field], patient[field]), $"Patient field '{field}' differs from the seed.");
            }

            Assert.Single(Composer.DataStore.ReceivedCalls(), c => c.GetMethodInfo().Name == nameof(IFhirDataStore.GetAsync));
            Assert.DoesNotContain(token, body, StringComparison.Ordinal);

            // Resource verification: credential construction count = 0 at the DI seam, although the Azure registrations stay (no IDENTITY_*).
            Assert.True(recorder.WrappedDescriptors > 0, "The credential seam wrapped no registration.");
            Assert.Contains(_composed.Services, d => d.ServiceType == typeof(TokenCredential));
            Assert.DoesNotContain(_composed.Services, d => d.ServiceType == typeof(ServiceIdentityOptions));
            Assert.Empty(recorder.Constructed);
            Assert.Empty(recorder.AzureIdentityCredentials);
            Assert.Empty(recorder.AzureIdentityEvents);

            // Negative: only the realm was contacted, through the substitute; no IMDS, Entra or Azure host anywhere.
            Assert.Empty(issuer.Violations);
            AssertHostsAllowedAndNotForbidden(issuer.RequestedHosts);
            AssertNoOutboundRequests();
            Assert.Empty(Composer.Identity.Requests);
            AssertNoVaultOrCredential(Composer.LastConfiguration);
            AssertNoIdentityProbes();
            AssertNoDisclosure(null, _sentinels.All.Append(token).ToArray());
            Log($"TC-MI-005: status {(int)response.StatusCode}; issuer received {string.Join(", ", issuer.Requests.Distinct())}; seam wrapped {recorder.WrappedDescriptors} descriptors, constructed {recorder.Constructed.Count}");
        }

        [Fact]
        public async Task TcMi006_GivenTheTokenFileIsMissing_WhenGettingAnAccessToken_ThenAcquisitionFailsNamingTheSettingWithoutARequest()
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            using var recorder = new CredentialConstructionRecorder();
            SubstitutedTokenEndpoint endpoint = new SubstitutedTokenEndpoint(_sentinels).Serve("success");
            IWebHost host = ComposeHost("local-identity-token-file-absent", endpoint.Handle, recorder);
            using IServiceScope scope = host.Services.CreateScope();
            IAccessTokenProvider provider = scope.ServiceProvider.GetRequiredService<IAccessTokenProvider>();
            Assert.False(System.IO.File.Exists(files.PathOf(MissingTokenFile)), "Precondition: the token path is not created.");

            // Act
            Exception exception = await Assert.ThrowsAnyAsync<Exception>(() => provider.GetAccessTokenForResourceAsync(DownstreamResource, TestContext.Current.CancellationToken));

            // Assert
            AssertAcquisitionFailure(exception, "local-identity-token-file-absent", endpoint);
            AssertLocalBranch(endpoint, recorder, files, exception);
        }

        [Fact]
        public async Task TcMi007_GivenKeycloakRejectsTheClient_WhenGettingAnAccessToken_ThenAcquisitionFailsWithoutFallbackOrDisclosure()
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            using var recorder = new CredentialConstructionRecorder();
            SubstitutedTokenEndpoint endpoint = new SubstitutedTokenEndpoint(_sentinels).Serve("invalid-client");
            IWebHost host = ComposeHost("local-identity", endpoint.Handle, recorder);
            using IServiceScope scope = host.Services.CreateScope();
            IAccessTokenProvider provider = scope.ServiceProvider.GetRequiredService<IAccessTokenProvider>();

            // Act
            Exception exception = await Assert.ThrowsAnyAsync<Exception>(() => provider.GetAccessTokenForResourceAsync(DownstreamResource, TestContext.Current.CancellationToken));

            // Assert
            AssertAcquisitionFailure(exception, "invalid-client", endpoint);
            AssertTokenRequest(Assert.Single(endpoint.Requests), files.ContentOf(TokenFile));
            AssertLocalBranch(endpoint, recorder, files, exception);
        }

        [Fact]
        public async Task TcMi008_GivenTheDiTokenCredential_WhenGettingATokenForADefaultScope_ThenTheKeycloakCredentialAnswersWithItsExpiry()
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            using var recorder = new CredentialConstructionRecorder();
            SubstitutedTokenEndpoint endpoint = new SubstitutedTokenEndpoint(_sentinels).Serve("success-lowercase-type-short-lived");
            IWebHost host = ComposeHost("local-identity", endpoint.Handle, recorder);
            using IServiceScope scope = host.Services.CreateScope();
            TokenCredential credential = scope.ServiceProvider.GetRequiredService<TokenCredential>();
            var context = new TokenRequestContext(new[] { new Uri(DownstreamResource, "/.default").ToString() });

            // Act
            DateTimeOffset requestTime = DateTimeOffset.UtcNow;
            AccessToken token = await credential.GetTokenAsync(context, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(endpoint.AccessTokenOf("success-lowercase-type-short-lived"), token.Token);
            Assert.InRange(token.ExpiresOn, requestTime, requestTime.AddSeconds(5));
            AssertTokenRequest(Assert.Single(endpoint.Requests), files.ContentOf(TokenFile));
            Assert.False(CredentialConstructionRecorder.IsAzureIdentity(credential), $"The DI TokenCredential is an Azure.Identity type ({credential.GetType().FullName}).");
            Assert.Equal(typeof(KeycloakServiceAccountTokenCredential), credential.GetType());
            AssertLocalBranch(endpoint, recorder, files, null, token.Token);
        }

        [Fact]
        public void TcMi009_GivenTheAzureLocalIdentity_WhenResolvingEveryInventoriedService_ThenEachResolvesToItsAzureLocalReplacement()
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            using var recorder = new CredentialConstructionRecorder();
            SubstitutedTokenEndpoint endpoint = new SubstitutedTokenEndpoint(_sentinels).Serve("success");
            IWebHost host = ComposeHost("local-identity", endpoint.Handle, recorder);
            List<JsonObject> items = AzureLocalTestData.Load(InventoryFile)["items"].AsArray().Select(i => i.AsObject()).ToList();

            // Items owned by 006 and the disabled items are asserted here; items owned by 008 by tasks 009 and 013 (frozen TC-MI-009).
            List<JsonObject> asserted = items.Where(i => i["diService"] != null && OwnedHere(i["port"].GetValue<string>())).ToList();
            Assert.Equal(new[] { "MI-USE-02", "MI-USE-03", "MI-USE-06", "MI-USE-07" }, asserted.Select(i => i["id"].GetValue<string>()));

            // Act
            using IServiceScope scope = host.Services.CreateScope();
            var resolved = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (JsonObject item in asserted)
            {
                resolved[item["id"].GetValue<string>()] = scope.ServiceProvider.GetService(TypeOf(item["diService"].GetValue<string>()));
            }

            // Assert: each item's frozen azureLocalResolution.
            foreach (JsonObject item in asserted)
            {
                string id = item["id"].GetValue<string>();
                AssertResolution(id, item["azureLocalResolution"].GetValue<string>(), resolved[id]);
            }

            // The two replaced services are the 006 implementations and share one credential (one token cache).
            var provider = Assert.IsType<KeycloakServiceAccountAccessTokenProvider>(resolved["MI-USE-02"]);
            var credential = Assert.IsType<KeycloakServiceAccountTokenCredential>(resolved["MI-USE-03"]);
            Assert.Same(credential, provider.TokenCredential);

            // Negative: no resolved instance is or holds an Azure.Identity credential; nothing was constructed through the Azure seams.
            foreach (object instance in resolved.Values.Where(v => v != null))
            {
                Assert.False(CredentialConstructionRecorder.IsAzureIdentity(instance), $"{instance.GetType().FullName} is an Azure.Identity type.");
                Assert.False(instance is IAccessTokenProvider p && CredentialConstructionRecorder.IsAzureIdentity(p.TokenCredential), "A token provider holds an Azure.Identity credential.");
            }

            Assert.Empty(recorder.AzureIdentityCredentials);
            Assert.DoesNotContain(recorder.Constructed, i => i.GetType().FullName == AzureAccessTokenProviderType);

            // AzureAccessTokenProvider may stay registered as itself (Add<T>().AsSelf()); it is unreachable when no registered implementation
            // takes the concrete type as a constructor dependency and no IAccessTokenProvider registration resolves to it.
            List<string> concreteConsumers = _composed.Services
                .Where(d => d.ImplementationType != null && d.ImplementationType.GetConstructors().SelectMany(c => c.GetParameters()).Any(p => p.ParameterType.FullName == AzureAccessTokenProviderType))
                .Select(d => d.ImplementationType.FullName)
                .ToList();
            Assert.Empty(concreteConsumers);
            Log($"TC-MI-009: residual AzureAccessTokenProvider self-registrations: {_composed.Services.Count(d => d.ServiceType.FullName == AzureAccessTokenProviderType)} (no consumer)");

            // Native-credential services (SQL, Blob/S3 initializers) do not depend on the service credential (Keycloak tokens never reach them).
            AssertNativeCredentialServicesDoNotUseTheServiceCredential();

            // Items 04/05 (owned by 008) are recorded, not asserted: their selection is task 008's (tasks 009/013 assert them).
            foreach (JsonObject item in items.Where(i => i["diService"] != null && !OwnedHere(i["port"].GetValue<string>())))
            {
                object current = scope.ServiceProvider.GetService(TypeOf(item["diService"].GetValue<string>()));
                Log($"TC-MI-009 deferred {item["id"]} ({item["port"]}): currently {current?.GetType().FullName ?? "not registered"}");
            }

            Assert.Empty(endpoint.Requests);
            AssertLocalBranch(endpoint, recorder, files, null);
            Log($"TC-MI-009: {string.Join("; ", resolved.Select(p => $"{p.Key}={p.Value?.GetType().FullName ?? "not registered"}"))}");
        }

        [Fact]
        public async Task TcMi010_GivenTheTokenEndpointIsUnavailable_WhenGettingAnAccessToken_ThenAcquisitionFailsWithoutFallback()
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            using var recorder = new CredentialConstructionRecorder();
            SubstitutedTokenEndpoint endpoint = new SubstitutedTokenEndpoint(_sentinels).Serve("unavailable");
            IWebHost host = ComposeHost("local-identity", endpoint.Handle, recorder);
            using IServiceScope scope = host.Services.CreateScope();
            IAccessTokenProvider provider = scope.ServiceProvider.GetRequiredService<IAccessTokenProvider>();

            // Act
            Exception exception = await Assert.ThrowsAnyAsync<Exception>(() => provider.GetAccessTokenForResourceAsync(DownstreamResource, TestContext.Current.CancellationToken));

            // Assert
            AssertAcquisitionFailure(exception, "unavailable", endpoint);
            Assert.All(endpoint.Requests, r => Assert.Equal(endpoint.Endpoint.Host, r.Url.Host));
            AssertLocalBranch(endpoint, recorder, files, exception);
        }

        private static bool OwnedHere(string port)
        {
            return port.StartsWith("006", StringComparison.Ordinal) || port.StartsWith("012", StringComparison.Ordinal);
        }

        private static Type TypeOf(string fullName)
        {
            Type type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(fullName, throwOnError: false))
                .FirstOrDefault(t => t != null);
            return type ?? throw new InvalidOperationException($"Inventory service type '{fullName}' is not loaded.");
        }

        private static Uri AuthorityOf(string baseFile)
        {
            return new Uri(AzureLocalTestData.Load(baseFile)["environment"]["set"][AuthorityVariable].GetValue<string>());
        }

        /// <summary>
        /// Interprets the frozen <c>azureLocalResolution</c> phrases; an unknown phrase fails, so no expectation is silently skipped.
        /// </summary>
        private static void AssertResolution(string id, string resolution, object instance)
        {
            if (resolution == "not registered")
            {
                Assert.True(instance == null, $"{id}: expected not registered, resolved {instance?.GetType().FullName}.");
                return;
            }

            Assert.True(instance != null, $"{id}: expected a registration ({resolution}).");
            int recognized = 0;
            foreach (Match match in Regex.Matches(resolution, @"implementation type is not (?<type>[\w.]+)"))
            {
                Assert.NotEqual(match.Groups["type"].Value, instance.GetType().FullName);
                recognized++;
            }

            if (resolution.Contains("assembly is not Azure.Identity", StringComparison.Ordinal))
            {
                Assert.False(CredentialConstructionRecorder.IsAzureIdentity(instance), $"{id}: {instance.GetType().FullName} is in Azure.Identity.");
                recognized++;
            }

            if (resolution.Contains("TokenCredential property (if non-null) is not an Azure.Identity type", StringComparison.Ordinal))
            {
                TokenCredential held = Assert.IsAssignableFrom<IAccessTokenProvider>(instance).TokenCredential;
                Assert.False(CredentialConstructionRecorder.IsAzureIdentity(held), $"{id}: holds {held?.GetType().FullName}.");
                recognized++;
            }

            Assert.True(recognized > 0, $"{id}: the frozen resolution '{resolution}' was not recognized by the test.");
        }

        /// <summary>
        /// The host composed through the production builder with the boundary substitutions, the identity boundary set to
        /// <paramref name="boundary"/> (the token endpoint or the realm), the production-composition recorder and the credential seam.
        /// </summary>
        private IWebHost ComposeHost(string overlay, Func<HttpRequestMessage, HttpResponseMessage> boundary, CredentialConstructionRecorder recorder)
        {
            string[] args = AzureLocalTestData.ApplyOverlay(Environment, OverlaysFile, overlay, _sentinels);
            if (boundary != null)
            {
                Composer.IdentityBoundary = boundary;
            }

            IWebHostBuilder builder = Composer.CreateBuilder(args)
                .ConfigureTestServices(SubstituteBoundaries)
                .ConfigureTestServices(recorder.Wrap);
#pragma warning disable CS0612, CS0618 // See ComposedServiceRecorder.
            builder = builder.ConfigureServices(services => services.AddSingleton<IStartupConfigureServicesFilter>(_composed));
#pragma warning restore CS0612, CS0618
            return Track(builder.Build());
        }

        private void SubstituteBoundaries(IServiceCollection services)
        {
            // Application Insights ingestion boundary (Azure twin only), as in TC-KC: channel and application-id lookup substituted; live
            // metrics and the Azure instance-metadata module (an IMDS client without a transport seam) switched off. Delivery is UNVERIFIED.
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

        private static async Task<HttpResponseMessage> Send(HttpClient client, string requestKey, string token)
        {
            JsonNode request = AzureLocalTestData.Load(RequestsFile)["requests"][requestKey];
            var message = new HttpRequestMessage(new HttpMethod(request["method"].GetValue<string>()), request["path"].GetValue<string>().TrimStart('/'));
            foreach (KeyValuePair<string, JsonNode> header in request["headers"].AsObject())
            {
                message.Headers.TryAddWithoutValidation(header.Key, header.Value.GetValue<string>().Replace(TokenPlaceholder, token, StringComparison.Ordinal));
            }

            return await client.SendAsync(message, TestContext.Current.CancellationToken);
        }

        /// <summary>
        /// Asserts one token-endpoint request against <c>token-request.expected.json#request</c>: method, URL, media type, the exact form
        /// (any order; <c>scope</c> optional and, when present, the resource with <c>/.default</c> removed) and the absent headers.
        /// </summary>
        private void AssertTokenRequest(SubstitutedTokenEndpoint.TokenEndpointRequest request, string assertionFileContent)
        {
            JsonObject expected = AzureLocalTestData.Load(SubstitutedTokenEndpoint.ExpectedRequestFile)["request"].AsObject();

            Assert.Equal(expected["method"].GetValue<string>(), request.Method);
            Assert.Equal(new Uri(expected["url"].GetValue<string>()), request.Url);
            Assert.Equal(expected["contentTypeMediaType"].GetValue<string>(), request.ContentMediaType);

            JsonObject form = expected["form"].AsObject();
            IReadOnlyList<string> optional = AzureLocalTestData.ReadStrings(expected["formOptional"]);
            Assert.All(request.Form.Keys, key => Assert.True(form.ContainsKey(key) || optional.Contains(key), $"Unexpected form field '{key}'."));
            foreach (KeyValuePair<string, JsonNode> field in form)
            {
                Assert.True(request.Form.ContainsKey(field.Key), $"Form field '{field.Key}' is missing.");
                string value = field.Value.GetValue<string>();
                if (field.Key == "client_assertion")
                {
                    Assert.Equal(assertionFileContent.TrimEnd('\r', '\n'), request.Form[field.Key]);
                }
                else
                {
                    Assert.Equal(value, request.Form[field.Key]);
                }
            }

            if (request.Form.TryGetValue("scope", out string scope))
            {
                Assert.Equal(DownstreamResource.GetLeftPart(UriPartial.Authority), scope);
            }

            foreach (string absent in AzureLocalTestData.ReadStrings(expected["headersAbsent"]))
            {
                Assert.DoesNotContain(request.HeaderNames, h => string.Equals(h, absent, StringComparison.OrdinalIgnoreCase));
            }

            // The client id is the configured one (overlay value).
            Assert.Equal(Composer.LastConfiguration[ClientIdVariable], request.Form["client_id"]);
        }

        /// <summary>
        /// Asserts <c>failures.expected.json#acquisitionFailures.&lt;key&gt;</c>.
        /// </summary>
        private static void AssertAcquisitionFailure(Exception exception, string key, SubstitutedTokenEndpoint endpoint)
        {
            JsonObject expected = AzureLocalTestData.Load(FailuresFile)["acquisitionFailures"][key].AsObject();

            Assert.Contains(exception.GetType().FullName, AzureLocalTestData.ReadStrings(expected["exceptionTypeAnyOf"]));
            foreach (string required in AzureLocalTestData.ReadStrings(expected["messageMustContain"]))
            {
                Assert.Contains(required, exception.Message, StringComparison.Ordinal);
            }

            foreach (string forbidden in AzureLocalTestData.ReadStrings(expected["messageMustNotContain"]))
            {
                Assert.DoesNotContain(Flatten(exception), e => e.Message.Contains(forbidden, StringComparison.Ordinal));
            }

            if (expected["tokenEndpointRequests"] is JsonValue exact)
            {
                Assert.Equal(exact.GetValue<int>(), endpoint.Requests.Count);
            }

            if (expected["tokenEndpointRequestsAtLeast"] is JsonValue atLeast)
            {
                Assert.True(endpoint.Requests.Count >= atLeast.GetValue<int>(), $"Expected at least {atLeast} token-endpoint requests, saw {endpoint.Requests.Count}.");
            }

            Log($"{key}: {exception.GetType().FullName}: {exception.Message} (token-endpoint requests {endpoint.Requests.Count})");
        }

        /// <summary>
        /// Local-branch tripwires (rules R3, R4, R5): only the TC-MI allowed host was requested, through the substitute; no forbidden host
        /// (IMDS, Entra, Azure) anywhere; no real outbound request or SQL open; no Azure.Identity credential or AzureAccessTokenProvider constructed
        /// at the DI seam and no Azure.Identity token request; no Key Vault credential or client; no IMDS probe variable; no token, assertion,
        /// client id, file path or sentinel in logs or the exception chain.
        /// </summary>
        private void AssertLocalBranch(SubstitutedTokenEndpoint endpoint, CredentialConstructionRecorder recorder, MountedFiles files, Exception exception, params string[] issuedTokens)
        {
            Assert.Empty(endpoint.Violations);
            AssertHostsAllowedAndNotForbidden(endpoint.Requests.Select(r => r.Url.Host));
            AssertNoOutboundRequests();
            Assert.Empty(Composer.Identity.Requests);
            AssertNoVaultOrCredential(Composer.LastConfiguration);
            AssertNoIdentityProbes();

            Assert.Empty(recorder.AzureIdentityCredentials);
            Assert.DoesNotContain(recorder.Constructed, i => i.GetType().FullName == AzureAccessTokenProviderType);
            Assert.Empty(recorder.AzureIdentityEvents);
            if (Composer.LastConfiguration[ClientIdVariable] != null)
            {
                // With IDENTITY_* selected, no registration of the two credential services keeps an Azure implementation to fall back to.
                Assert.DoesNotContain(
                    _composed.Services,
                    d => (d.ServiceType == typeof(TokenCredential) || d.ServiceType == typeof(IAccessTokenProvider))
                        && ComposedServiceRecorder.ImplementationTypeNames(d).Any(n => n == AzureAccessTokenProviderType || n.StartsWith("Azure.Identity.", StringComparison.Ordinal)));
            }

            AssertNoDisclosure(exception, Secrets(endpoint, files).Concat(issuedTokens).ToArray());
            Log($"token endpoint received {endpoint.Requests.Count} request(s); seam constructed: {string.Join(", ", recorder.Constructed.Select(i => i.GetType().Name))}");
        }

        private IEnumerable<string> Secrets(SubstitutedTokenEndpoint endpoint, MountedFiles files)
        {
            return _sentinels.All
                .Concat(files.WrittenContents)
                .Concat(endpoint.IssuedAccessTokens)
                .Append(files.Directory)
                .Append(AzureLocalTestData.Load(OverlaysFile)["overlays"]["local-identity"]["environment"]["set"][ClientIdVariable].GetValue<string>());
        }

        private static void AssertHostsAllowedAndNotForbidden(IEnumerable<string> substitutedHosts)
        {
            JsonObject tripwire = AzureLocalTestData.Load(TripwireHostsFile);
            IReadOnlyList<string> allowed = AzureLocalTestData.ReadStrings(tripwire["allowedOnAzureLocalPaths"][SectionKey]);
            JsonObject forbidden = tripwire["forbiddenOnAzureLocalPaths"].AsObject();
            IReadOnlyList<string> exactHosts = AzureLocalTestData.ReadStrings(forbidden["exactHosts"]);
            IReadOnlyList<string> suffixes = AzureLocalTestData.ReadStrings(forbidden["suffixes"]);

            List<string> hosts = substitutedHosts.ToList();
            Assert.All(hosts, host => Assert.Contains(host, allowed, StringComparer.OrdinalIgnoreCase));

            IEnumerable<string> observed = hosts.Concat(OutboundRequestTripwire.Instance.HttpRequests.Select(r => r.Host)).Where(h => !string.IsNullOrEmpty(h));
            foreach (string host in observed)
            {
                Assert.DoesNotContain(exactHosts, e => string.Equals(e, host, StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(suffixes, s => string.Equals(host, s, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + s, StringComparison.OrdinalIgnoreCase));
            }
        }

        private void AssertNoIdentityProbes()
        {
            JsonObject tripwire = AzureLocalTestData.Load(TripwireHostsFile);
            foreach (string probe in AzureLocalTestData.ReadStrings(tripwire["forbiddenOnAzureLocalPaths"]["environmentProbes"]))
            {
                Assert.Null(Composer.LastConfiguration[probe]);
            }
        }

        /// <summary>
        /// Keycloak tokens are never attached to services that use native credentials: in the production composition (before any test
        /// substitution) no implementation of the SQL connection builder or the Blob client initializers depends, directly or through
        /// registered dependencies, on <see cref="TokenCredential"/>, <see cref="IAccessTokenProvider"/> or the Keycloak credential.
        /// Factory registrations cannot be inspected; they are listed in the test output.
        /// </summary>
        private void AssertNativeCredentialServicesDoNotUseTheServiceCredential()
        {
            Type[] nativeServices = { typeof(ISqlConnectionBuilder), typeof(IExportClientInitializer<BlobServiceClient>), typeof(Microsoft.Health.Fhir.Azure.IntegrationDataStore.IIntegrationDataStoreClientInitializer) };
            IReadOnlyList<Microsoft.Extensions.DependencyInjection.ServiceDescriptor> services = _composed.Services;
            var opaque = new List<string>();

            foreach (Type native in nativeServices)
            {
                List<Type> implementations = services
                    .Where(d => !d.IsKeyedService && d.ImplementationType != null && native.IsAssignableFrom(d.ImplementationType))
                    .Select(d => d.ImplementationType)
                    .Distinct()
                    .ToList();

                opaque.AddRange(services.Where(d => !d.IsKeyedService && d.ServiceType == native && d.ImplementationType == null && d.ImplementationInstance == null).Select(_ => native.Name + " (factory)"));
                Assert.True(implementations.Count > 0 || opaque.Any(o => o.StartsWith(native.Name, StringComparison.Ordinal)), $"{native.Name} is not registered in the production composition.");

                foreach (Type implementation in implementations)
                {
                    string path = FindCredentialDependency(implementation, services, new HashSet<Type>(), depth: 0);
                    Assert.True(path == null, $"{native.Name} implementation {implementation.FullName} depends on the service credential: {path}");
                }

                Log($"native-credential service {native.Name}: implementations {string.Join(", ", implementations.Select(t => t.FullName))}");
            }

            if (opaque.Count > 0)
            {
                Log($"factory registrations not inspectable: {string.Join(", ", opaque.Distinct())}");
            }
        }

        private static string FindCredentialDependency(Type type, IReadOnlyList<Microsoft.Extensions.DependencyInjection.ServiceDescriptor> services, HashSet<Type> visited, int depth)
        {
            if (depth > 6 || !visited.Add(type))
            {
                return null;
            }

            foreach (ParameterInfo parameter in type.GetConstructors().SelectMany(c => c.GetParameters()))
            {
                Type dependency = parameter.ParameterType;
                if (typeof(TokenCredential).IsAssignableFrom(dependency) || typeof(IAccessTokenProvider).IsAssignableFrom(dependency) || dependency == typeof(ServiceIdentityOptions))
                {
                    return $"{type.Name}({dependency.Name})";
                }

                foreach (Type next in services.Where(d => !d.IsKeyedService && d.ServiceType == dependency && d.ImplementationType != null).Select(d => d.ImplementationType).Distinct())
                {
                    string path = FindCredentialDependency(next, services, visited, depth + 1);
                    if (path != null)
                    {
                        return $"{type.Name} -> {path}";
                    }
                }
            }

            return null;
        }

        private static void Log(string message)
        {
            TestContext.Current.TestOutputHelper?.WriteLine(message);
        }
    }
}
