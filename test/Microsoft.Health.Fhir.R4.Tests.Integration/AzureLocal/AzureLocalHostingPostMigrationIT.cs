// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.ApplicationInsights.AspNetCore.Extensions;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Http;
using Microsoft.Health.Fhir.Api.Features.Health;
using Microsoft.Health.Fhir.Core.Extensions;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using OpenTelemetry.Exporter;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Frozen TC-HOST001-009: production R4 composition and HTTP pipeline, with only external
    /// boundaries substituted. Live image, service protocols, cluster and disconnected restart are UNVERIFIED.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, "AzureLocalHosting")]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class AzureLocalHostingPostMigrationIT : SecretsConfigurationTestBase
    {
        private const string Overlays = "configuration/host.overlays.json";
        private const string Expectations = "expectations/host/hosting.expected.json";
        private const string Requests = "inputs/http/requests.json";
        private const string Hosts = "expectations/host/outbound-tripwire.hosts.json";
        private readonly AzureLocalTestData.SentinelValues _sentinels = new();
        private readonly JsonObject _expected = AzureLocalTestData.Load(Expectations);
        private readonly List<string> _tokens = new();
        private readonly List<string> _constructedClients = new();
        private readonly List<SubstitutedTokenEndpoint> _tokenEndpoints = new();
        private IReadOnlyList<ServiceDescriptor> _services;

        [Fact]
        public async Task TcHost001_AnonymousProbes()
        {
            // Arrange / Act / Assert: each target owns a separate environment and host lifetime.
            foreach (string target in new[] { "local-hosting", "azure-aca" })
            {
                var scope = new ProcessEnvironmentScope();
                try
                {
                    using var files = new MountedFiles(_sentinels);
                    using var credentials = new CredentialConstructionRecorder();
                    using IWebHost host = Build(scope, target, credentials, out SubstitutedOtlpCollector collector, out SubstitutedIdentityProvider issuer);
                    using (issuer)
                    {
                        await host.StartAsync(TestContext.Current.CancellationToken);
                        using HttpResponseMessage response = await Send(host, "health");
                        TestContext.Current.TestOutputHelper?.WriteLine($"Probe target={target}: {await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)}");
                        Assert.Equal(_expected["runtime"]["health"]["status"].GetValue<int>(), (int)response.StatusCode);
                        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                        foreach (string text in AzureLocalTestData.ReadStrings(_expected["runtime"]["health"]["bodyMustContain"]))
                        {
                            Assert.Contains(text, body, StringComparison.Ordinal);
                        }

                        Assert.Empty(response.Headers.WwwAuthenticate);
                        await host.StopAsync(TestContext.Current.CancellationToken);
                        host.Dispose();
                        AssertBoundaries(target, issuer, collector, credentials);
                    }
                }
                finally
                {
                    scope.RestoreAndVerify();
                }
            }
        }

        [Fact]
        public async Task TcHost002_ForwardedOrigin()
        {
            // Arrange: the three exact frozen rows plus explicit disabled-gate/Azure-default control.
            JsonNode forwarded = AzureLocalTestData.Load("expectations/kc/smart-configuration.expected.json")["forwarded-keycloak"];
            foreach ((string target, string peer, bool enabled, bool applied) in new[]
            {
                ("local-hosting", "192.0.2.10", true, true),
                ("local-hosting-forwarded-trusted-network", "10.244.1.5", true, true),
                ("local-hosting-forwarded-trusted-network", "192.0.2.10", true, false),
                ("local-hosting-forwarded-trusted-network", "10.244.1.5", false, false),
            })
            {
                var scope = new ProcessEnvironmentScope();
                try
                {
                    using var files = new MountedFiles(_sentinels);
                    using var credentials = new CredentialConstructionRecorder();
                    using IWebHost host = Build(scope, target, credentials, out SubstitutedOtlpCollector collector, out SubstitutedIdentityProvider issuer, enabled);
                    using (issuer)
                    {
                        await host.StartAsync(TestContext.Current.CancellationToken);
                        JsonNode request = AzureLocalTestData.Load(Requests)["requests"]["smart-configuration-forwarded"];

                        // Act: actual forwarded-header middleware, not a controller/helper invocation.
                        HttpContext context = await host.GetTestServer().SendAsync(
                            c =>
                            {
                                c.Connection.RemoteIpAddress = IPAddress.Parse(peer);
                                c.Request.Scheme = "http";
                                c.Request.Host = new HostString("localhost");
                                c.Request.Method = request["method"].GetValue<string>();
                                c.Request.Path = request["path"].GetValue<string>();
                                foreach (KeyValuePair<string, JsonNode> header in request["headers"].AsObject())
                                {
                                    c.Request.Headers[header.Key] = header.Value.GetValue<string>();
                                }
                            },
                            TestContext.Current.CancellationToken);
                        using var reader = new StreamReader(context.Response.Body);
                        string body = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
                        JsonNode actual = JsonNode.Parse(body);

                        // Assert: scheme/host become the FHIR service's externally generated base URL only when gated/trusted.
                        Assert.Equal(200, context.Response.StatusCode);
                        string expectedUrl = applied ? forwarded["properties"]["introspection_endpoint"].GetValue<string>() : "http://localhost/connect/introspect";
                        Assert.Equal(expectedUrl, actual["introspection_endpoint"]?.GetValue<string>());
                        if (!applied)
                        {
                            Assert.DoesNotContain(new Uri(forwarded["properties"]["introspection_endpoint"].GetValue<string>()).Host, body, StringComparison.OrdinalIgnoreCase);
                        }

                        await host.StopAsync(TestContext.Current.CancellationToken);
                        host.Dispose();
                        AssertBoundaries(target, issuer, collector, credentials);
                    }
                }
                finally
                {
                    scope.RestoreAndVerify();
                }
            }
        }

        [Fact]
        public void TcHost003_DisabledFeatures()
        {
            // Arrange / Act: production Program/Startup select all local providers together.
            using var files = new MountedFiles(_sentinels);
            using var credentials = new CredentialConstructionRecorder();
            using IWebHost host = Build(Environment, "local-hosting", credentials, out SubstitutedOtlpCollector collector, out SubstitutedIdentityProvider issuer);
            using (issuer)
            {
                // Assert every frozen disabled-feature property and real credential selection.
                AssertDisabledFeatures(host);
                Assert.IsType<KeycloakServiceAccountTokenCredential>(host.Services.GetRequiredService<TokenCredential>());
                Assert.IsType<KeycloakServiceAccountAccessTokenProvider>(host.Services.GetRequiredService<IAccessTokenProvider>());
                AssertBoundaries("local-hosting", issuer, collector, credentials);
            }
        }

        [Fact]
        public async Task TcHost004_RestartAndAuthorization()
        {
            // Arrange: one test owns both cold production host lifetimes. No process/network restart is implied.
            using var files = new MountedFiles(_sentinels);
            Composer.PreserveStorageRegistrations = true;
            Composer.SeedPatientFromPath(AzureLocalTestData.PathOf("seed-data/patient-azlocal-001.json"));
            JsonNode expectedRead = AzureLocalTestData.Load("expectations/kc/http-responses.expected.json")["responses"]["patient-001-200"];
            JsonObject seed = AzureLocalTestData.Load(expectedRead["body"].GetValue<string>());
            for (int run = 0; run < 2; run++)
            {
                using var credentials = new CredentialConstructionRecorder();
                using IWebHost host = Build(Environment, "local-hosting", credentials, out SubstitutedOtlpCollector collector, out SubstitutedIdentityProvider issuer);
                using (issuer)
                {
                    // Act: startup (including non-SQL background services), representative public and authenticated requests.
                    await host.StartAsync(TestContext.Current.CancellationToken);
                    using HttpResponseMessage metadata = await Send(host, "metadata");
                    Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
                    JsonNode capability = JsonNode.Parse(await metadata.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
                    Assert.Equal("CapabilityStatement", capability["resourceType"]?.GetValue<string>());
                    Assert.Equal("4.0.1", capability["fhirVersion"]?.GetValue<string>());
                    using HttpResponseMessage read = await Send(host, "read-patient-001", issuer, "kc-reader");
                    Assert.Equal(expectedRead["status"].GetValue<int>(), (int)read.StatusCode);
                    Assert.Equal(expectedRead["contentTypeMediaType"].GetValue<string>(), read.Content.Headers.ContentType?.MediaType);
                    Assert.Equal(expectedRead["etag"].GetValue<string>(), read.Headers.ETag?.ToString());
                    JsonNode patient = JsonNode.Parse(await read.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
                    foreach (string field in new[] { "resourceType", "id", "active", "name", "gender", "birthDate", "meta" })
                    {
                        Assert.True(JsonNode.DeepEquals(seed[field], patient[field]), $"Patient {field} must match the frozen seed.");
                    }

                    // Security positive/negative controls go through the same real JWT bearer and RBAC pipeline.
                    using HttpResponseMessage anonymous = await Send(host, "read-patient-001-anonymous");
                    Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
                    Assert.NotEmpty(anonymous.Headers.WwwAuthenticate);
                    using HttpResponseMessage forbidden = await Send(host, "read-patient-001", issuer, "kc-no-roles");
                    Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
                    AssertDisabledFeatures(host);
                    Assert.IsType<KeycloakServiceAccountTokenCredential>(host.Services.GetRequiredService<TokenCredential>());
                    Assert.IsType<KeycloakServiceAccountAccessTokenProvider>(host.Services.GetRequiredService<IAccessTokenProvider>());
                    await host.StopAsync(TestContext.Current.CancellationToken);
                    host.Dispose(); // flush exporters before asserting outbound tripwires

                    // Assert: all observations accumulate across the two runs; none reset to hide restart traffic.
                    AssertBoundaries("local-hosting", issuer, collector, credentials);
                    Assert.NotEmpty(collector.Requests);
                    TestContext.Current.TestOutputHelper?.WriteLine($"Cold lifetime {run + 1}: metadata200/read200/anonymous401/noRoles403; issuer={issuer.Requests.Count}, OTLP={collector.Requests.Count}, realHTTP=0, SQLopens=0.");
                }
            }
        }

        [Fact]
        public void TcHost005_RuntimeImage()
        {
            // Arrange
            JsonNode expected = _expected["static"]["dockerfile"];
            string source = File.ReadAllText(Path.Combine(RepositoryRoot(), expected["path"].GetValue<string>()));

            // Act
            string runtime = source.Substring(source.LastIndexOf("\nFROM ", StringComparison.Ordinal));

            // Assert
            foreach (string line in AzureLocalTestData.ReadStrings(expected["runtimeStageMustContainLines"]))
            {
                Assert.Contains(line, runtime, StringComparison.Ordinal);
            }

            Assert.Contains(expected["runtimeEnvMustContain"].GetValue<string>(), runtime, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"(?im)^\s*USER\s+(root|0)\s*$", runtime);
        }

        [Fact]
        public void TcHost006_ProtectedTrees()
        {
            // Arrange: immutable001 snapshot content is equivalent to its recorded snapshot-HEAD blob evidence.
            string snapshot = Path.Combine(Path.GetTempPath(), "fhir-baseline-snapshot-azlocal-001-20261210195459");
            string root = RepositoryRoot();

            // Act / Assert: all listed templates byte-identical, and no new/deleted protected files.
            foreach (string path in AzureLocalTestData.ReadStrings(_expected["static"]["azureTemplatesUnchanged"]["paths"]))
            {
                Assert.Equal(File.ReadAllBytes(Path.Combine(snapshot, path)), File.ReadAllBytes(Path.Combine(root, path)));
            }

            Assert.Equal(2, AzureLocalTestData.ReadStrings(_expected["static"]["protectedPaths"]["mustBeUnchanged"]).Count);
            AssertTree(root, "samples/templates", 9, "5D4B4347EA5155FCD160304D94F66A150CC5C5AF7CD168F90D1C62C4B16DE644");
            AssertTree(root, "samples/azure-local/k3d", 4, "5915E6185731BBF139149EA285C5A696403DDB965B653D50616B0746122A2864");
            AssertTree(root, "samples/azure-local/aks", 1, "9607EBE415752888476434EED540276DA474D97069EBB1DA97736041646454D9");
        }

        [Fact]
        public void TcHost007_PortableDefinition()
        {
            // Arrange / Act: EP12 only; offline CLI compilation is a separate task verification step.
            string source = Definition();
            string doc = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy/azure-local/r4/README.md"));
            JsonObject settings = AzureLocalTestData.Load(Overlays)["overlays"]["local-hosting"]["environment"]["set"].AsObject();
            Assert.Equal(7, AzureLocalTestData.ReadStrings(_expected["static"]["radiusDefinition"]["mustContain"]).Count);

            // Assert semantic items, not the English descriptions as literal source substrings.
            Assert.Contains("extension radius", source, StringComparison.Ordinal);
            Assert.Contains("Radius.Compute/containers@", source, StringComparison.Ordinal);
            Assert.Contains("Radius.Compute/routes@", source, StringComparison.Ordinal);
            Assert.Matches(@"(?m)^param image string\s*$", source);
            Assert.Contains("image: pinnedImage", source, StringComparison.Ordinal);
            Assert.Contains("@sha256:", source, StringComparison.Ordinal);
            foreach (string probe in new[] { "readinessProbe", "livenessProbe" })
            {
                Assert.Matches(probe + @":\s*\{\s*httpGet:\s*\{\s*path: '/health/check'\s*port: 8080", source);
            }

            Assert.Contains("runAsNonRoot: true", source, StringComparison.Ordinal);
            Assert.Contains("runAsUser: 1654", source, StringComparison.Ordinal);
            Assert.Contains("podSecurityContext:", source, StringComparison.Ordinal);
            Assert.Contains("sql: { source: sql.id }", source, StringComparison.Ordinal);
            Assert.Contains("source: storage.id", source, StringComparison.Ordinal);
            Assert.Contains("Radius.Data/sqlServerDatabases@", source, StringComparison.Ordinal);
            Assert.Contains("Radius.Storage/objectStorage@", source, StringComparison.Ordinal);
            foreach (string key in settings.Select(p => p.Key))
            {
                // Ordinary Recipe connection/Pack values must be read directly, NOT expanded before their injection.
                Assert.True(source.Contains(key, StringComparison.Ordinal) || doc.Contains(key, StringComparison.Ordinal), $"Missing producer contract for {key}.");
            }

            Assert.Contains("containerEnvFromSecrets", doc, StringComparison.Ordinal);
            Assert.Contains("disableDefaultEnvVars: true", source, StringComparison.Ordinal);
            Assert.Contains("SQL Server **2025 or later**", doc, StringComparison.Ordinal);
        }

        [Fact]
        public async Task TcHost008_UnhealthyProbe()
        {
            foreach (string target in new[] { "local-hosting", "azure-aca" })
            {
                // Arrange: initialize real health check before shifting only its clock; do not publish readiness notification.
                var scope = new ProcessEnvironmentScope();
                try
                {
                    using var files = new MountedFiles(_sentinels);
                    using var credentials = new CredentialConstructionRecorder();
                    using IWebHost host = Build(scope, target, credentials, out SubstitutedOtlpCollector collector, out SubstitutedIdentityProvider issuer);
                    using (issuer)
                    {
                        await host.StartAsync(TestContext.Current.CancellationToken);
                        _ = host.Services.GetRequiredService<StorageInitializedHealthCheck>();
                        using (Mock.Property(() => ClockResolver.TimeProvider, new AdvancedClock()))
                        {
                            // Act
                            using HttpResponseMessage response = await Send(host, "health");
                            JsonNode body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

                            // Assert
                            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
                            Assert.Contains(body["details"].AsArray(), d => d["name"]?.GetValue<string>() == nameof(StorageInitializedHealthCheck) && d["status"]?.GetValue<string>() == "Unhealthy");
                            Assert.Empty(response.Headers.WwwAuthenticate);
                        }

                        Assert.Equal(200, _expected["runtime"]["health"]["status"].GetValue<int>());
                        await host.StopAsync(TestContext.Current.CancellationToken);
                        host.Dispose();
                        AssertBoundaries(target, issuer, collector, credentials);
                    }
                }
                finally
                {
                    scope.RestoreAndVerify();
                }
            }
        }

        [Fact]
        public void TcHost009_NoCloudOrSecrets()
        {
            // Arrange / Act
            string source = Definition();

            // Assert every forbidden literal plus the frozen last-item secret-pattern rule.
            string[] forbidden = AzureLocalTestData.ReadStrings(_expected["static"]["radiusDefinition"]["mustNotContain"]).ToArray();
            foreach (string text in forbidden.SkipLast(1))
            {
                Assert.DoesNotContain(text, source, StringComparison.OrdinalIgnoreCase);
            }

            Assert.Contains("Password=", forbidden.Last(), StringComparison.Ordinal);
            Assert.DoesNotContain("Password=", source, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(@"[A-Za-z0-9+/]{40,}={0,2}", source);
        }

        private static string RepositoryRoot()
        {
            DirectoryInfo directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Microsoft.Health.Fhir.sln")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        private static void AssertTree(string root, string relative, int count, string expectedHash)
        {
            string[][] rows = Directory.GetFiles(Path.Combine(root, relative), "*", SearchOption.AllDirectories)
                .Select(p => new[] { Path.GetRelativePath(root, p).Replace('\\', '/'), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))) })
                .OrderBy(p => p[0], StringComparer.Ordinal).ToArray();
            Assert.Equal(count, rows.Length);
            Assert.Equal(expectedHash, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(rows)))));
        }

        private static string Definition()
        {
            string root = RepositoryRoot();
            string[] paths = Directory.GetFiles(Path.Combine(root, "deploy"), "app.bicep", SearchOption.AllDirectories);
            string path = Assert.Single(paths);
            Assert.Equal("deploy/azure-local/r4/app.bicep", Path.GetRelativePath(root, path).Replace('\\', '/'));
            return File.ReadAllText(path);
        }

        private IWebHost Build(ProcessEnvironmentScope scope, string target, CredentialConstructionRecorder credentials, out SubstitutedOtlpCollector collector, out SubstitutedIdentityProvider issuer, bool? forwardedEnabled = null)
        {
            string[] args = AzureLocalTestData.ApplyOverlay(scope, Overlays, target, _sentinels);
            scope.Set("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf");
            if (forwardedEnabled.HasValue)
            {
                scope.Set("ASPNETCORE_FORWARDEDHEADERS_ENABLED", forwardedEnabled.Value.ToString());
            }

            IConfiguration configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            issuer = new SubstitutedIdentityProvider().Serve(target == "azure-aca" ? "entra" : "keycloak", new Uri(configuration["FhirServer:Security:Authentication:Authority"]));
            var identity = issuer;
            var endpoint = new SubstitutedTokenEndpoint(_sentinels).Serve("success");
            _tokenEndpoints.Add(endpoint);
            Composer.IdentityBoundary = r => r.RequestUri == endpoint.Endpoint ? endpoint.Handle(r) : identity.Handle(r);
            collector = new SubstitutedOtlpCollector(AzureLocalTestData.Load("inputs/http/otlp-collector.responses.json")["acceptAll"].AsObject());
            var receiver = collector;
            return Composer.CreateBuilder(args).ConfigureTestServices(services =>
            {
                _services = services.ToArray();

                // Use the exporter's public transport seam as well as named clients, including
                // shutdown-time log export after the factory's service scope has been disposed.
                services.PostConfigureAll<OtlpExporterOptions>(options => options.HttpClientFactory = () => new HttpClient(receiver.CreateHandler("OtlpTransport")));
                foreach (string clientName in SubstitutedOtlpCollector.ExporterClientNames)
                {
                    services.PostConfigure<HttpClientFactoryOptions>(clientName, options => options.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = receiver.CreateHandler(clientName)));
                }

                if (services.Any(d => d.ServiceType == typeof(ITelemetryChannel)))
                {
                    services.RemoveAll<ITelemetryChannel>();
                    services.AddSingleton(Substitute.For<ITelemetryChannel>());
                    services.RemoveAll<IApplicationIdProvider>();
                    services.AddSingleton(Substitute.For<IApplicationIdProvider>());
                    services.PostConfigure<ApplicationInsightsServiceOptions>(o =>
                    {
                        o.EnableQuickPulseMetricStream = false;
                        o.EnableAzureInstanceMetadataTelemetryModule = false;
                    });
                }

                IDatabaseStatusReporter status = Substitute.For<IDatabaseStatusReporter>();
                status.IsCustomerManagerKeyProperlySetAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
                services.RemoveAll<IDatabaseStatusReporter>();
                services.AddSingleton(status);

                // Only the external SQL connectivity query is mocked. StorageInitializedHealthCheck
                // and BehaviorHealthCheck remain production checks with unchanged result mapping.
                IHealthCheck sqlConnectivity = Substitute.For<IHealthCheck>();
                sqlConnectivity.CheckHealthAsync(Arg.Any<HealthCheckContext>(), Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult(HealthCheckResult.Healthy("Synthetic SQL connectivity boundary.")));
                services.PostConfigure<HealthCheckServiceOptions>(options =>
                {
                    HealthCheckRegistration registration = Assert.Single(options.Registrations, r => r.Name == "DataStoreHealthCheck");
                    registration.Factory = _ => sqlConnectivity;
                });
                credentials.Wrap(services);
                ObserveClientConstruction(services);
            }).Build();
        }

        private void ObserveClientConstruction(IServiceCollection services)
        {
            for (int i = 0; i < services.Count; i++)
            {
                ServiceDescriptor original = services[i];
                string name = original.ServiceType.FullName ?? string.Empty;
                if (original.IsKeyedService || original.ServiceType.IsGenericTypeDefinition || !name.Contains("Client", StringComparison.Ordinal)
                    || !(name.Contains("Cosmos", StringComparison.Ordinal) || name.Contains("ContainerRegistry", StringComparison.Ordinal) || name.Contains("Embedding", StringComparison.Ordinal)))
                {
                    continue;
                }

                services[i] = ServiceDescriptor.Describe(
                    original.ServiceType,
                    provider =>
                    {
                        object instance = original.ImplementationInstance ?? original.ImplementationFactory?.Invoke(provider) ?? ActivatorUtilities.CreateInstance(provider, original.ImplementationType);
                        _constructedClients.Add(instance.GetType().FullName);
                        return instance;
                    },
                    original.Lifetime);
            }
        }

        private async Task<HttpResponseMessage> Send(IWebHost host, string key, SubstitutedIdentityProvider issuer = null, string tokenName = null)
        {
            JsonNode request = AzureLocalTestData.Load(Requests)["requests"][key];
            var message = new HttpRequestMessage(new HttpMethod(request["method"].GetValue<string>()), request["path"].GetValue<string>());
            foreach (KeyValuePair<string, JsonNode> header in request["headers"].AsObject())
            {
                string value = header.Value.GetValue<string>();
                if (value.Contains("<token:NAME>", StringComparison.Ordinal))
                {
                    string token = issuer.MintToken(tokenName);
                    _tokens.Add(token);
                    value = value.Replace("<token:NAME>", token, StringComparison.Ordinal);
                }

                message.Headers.TryAddWithoutValidation(header.Key, value);
            }

            return await host.GetTestClient().SendAsync(message, TestContext.Current.CancellationToken);
        }

        private void AssertDisabledFeatures(IWebHost host)
        {
            JsonNode expected = _expected["runtime"]["disabledFeatures"];
            IConfiguration configuration = GetConfiguration(host);
            foreach (KeyValuePair<string, JsonNode> pair in expected["configurationValues"].AsObject())
            {
                string actual = configuration[pair.Key];
                if (pair.Value == null)
                {
                    Assert.True(string.IsNullOrEmpty(actual));
                }
                else if (bool.TryParse(pair.Value.GetValue<string>(), out bool boolean))
                {
                    Assert.Equal(boolean, bool.Parse(actual));
                }
                else
                {
                    Assert.Equal(pair.Value.GetValue<string>(), actual);
                }
            }

            foreach (string absent in AzureLocalTestData.ReadStrings(expected["servicesNotRegistered"]))
            {
                Assert.DoesNotContain(_services, d => d.ServiceType.FullName == absent);
            }

            Assert.Equal(expected["convertDataContainerRegistryServersCount"].GetValue<int>(), configuration.GetSection("FhirServer:Operations:ConvertData:ContainerRegistryServers").GetChildren().Count(c => !string.IsNullOrEmpty(c.Value)));
            Assert.Equal(expected["ociArtifactsWithNonEmptyLoginServer"].GetValue<int>(), configuration.GetSection("FhirServer:ArtifactStore:OciArtifacts").GetChildren().Count(c => !string.IsNullOrEmpty(c["LoginServer"])));
            Assert.DoesNotContain(_services, d => d.ServiceType.FullName == "Microsoft.ApplicationInsights.Extensibility.TelemetryConfiguration");
            Assert.DoesNotContain(_services, d => ComposedServiceRecorder.ImplementationTypeNames(d).Any(n => n.Contains("AzureMonitor", StringComparison.Ordinal)));
            Assert.DoesNotContain(_services, d => ComposedServiceRecorder.ImplementationTypeNames(d).Any(n => n.Contains("AzureAccessTokenClientInitializer", StringComparison.Ordinal) || n.Contains("AzureConnectionStringClientInitializer", StringComparison.Ordinal)));
            Assert.Empty(_constructedClients);
            Assert.Empty(Composer.CosmosClientInitializer.ReceivedCalls());
        }

        private void AssertBoundaries(string target, SubstitutedIdentityProvider issuer, SubstitutedOtlpCollector collector, CredentialConstructionRecorder credentials)
        {
            JsonNode hosts = AzureLocalTestData.Load(Hosts);
            Assert.Empty(issuer.Violations);
            Assert.All(_tokenEndpoints, e => Assert.Empty(e.Violations));
            Assert.All(_tokenEndpoints, e => Assert.Empty(e.Requests));
            AssertNoOutboundRequests();
            if (target != "azure-aca")
            {
                IReadOnlyList<string> allowed = AzureLocalTestData.ReadStrings(hosts["allowedOnAzureLocalPaths"]["TC-HOST"]);
                IEnumerable<string> observed = issuer.RequestedHosts.Concat(collector.Requests.Select(r => r.HostAndPort));
                foreach (string host in observed)
                {
                    Assert.Contains(host, allowed, StringComparer.OrdinalIgnoreCase);
                    string hostOnly = host.Split(':')[0];
                    Assert.DoesNotContain(AzureLocalTestData.ReadStrings(hosts["forbiddenOnAzureLocalPaths"]["exactHosts"]), h => h.Equals(hostOnly, StringComparison.OrdinalIgnoreCase));
                    Assert.DoesNotContain(AzureLocalTestData.ReadStrings(hosts["forbiddenOnAzureLocalPaths"]["suffixes"]), s => hostOnly.Equals(s, StringComparison.OrdinalIgnoreCase) || hostOnly.EndsWith("." + s, StringComparison.OrdinalIgnoreCase));
                }

                AssertNoVaultOrCredential(Composer.LastConfiguration);
                Assert.Empty(credentials.AzureIdentityCredentials);
                Assert.Empty(credentials.AzureIdentityEvents);
                Assert.Empty(_constructedClients);
                foreach (string probe in AzureLocalTestData.ReadStrings(hosts["forbiddenOnAzureLocalPaths"]["environmentProbes"]))
                {
                    Assert.Null(Composer.LastConfiguration[probe]);
                }
            }

            AssertNoDisclosure(null, _sentinels.All.Concat(_tokens).ToArray());
        }

        private sealed class AdvancedClock : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddMinutes(6);
        }
    }
}
