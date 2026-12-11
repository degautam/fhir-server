// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core.Pipeline;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.ApplicationInsights.AspNetCore.Extensions;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration;
using Microsoft.Health.Fhir.Web;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Post-migration verification of the frozen TC-OTEL section (task 003): Application Insights / Azure Monitor → OpenTelemetry over OTLP.
    /// One method per TC-OTEL case. The R4 host is composed through the production <c>Program.CreateWebHostBuilder</c> and <c>Startup</c>
    /// with TestServer (rule R1). Only the external boundaries of <c>infra-decision-table.md</c> are substituted (rule R2): the OTLP
    /// Collector at the exporter's HTTP transport, Application Insights / Azure Monitor ingestion, identity discovery, SQL, Blob and Cosmos.
    /// Every check here is <b>mocked</b>; wire compatibility with a live Collector is UNVERIFIED (validation.md #4).
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.TelemetryOtlp)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class TelemetryOtlpPostMigrationTests : SecretsConfigurationTestBase
    {
        private const string OverlaysFile = "configuration/otel.overlays.json";
        private const string SelectionFile = "expectations/otel/telemetry-selection.expected.json";
        private const string CollectorResponsesFile = "inputs/http/otlp-collector.responses.json";
        private const string RequestsFile = "inputs/http/requests.json";
        private const string TripwireHostsFile = "expectations/host/outbound-tripwire.hosts.json";
        private const string SectionKey = "TC-OTEL";
        private const string OtlpEndpointSetting = "OTEL_EXPORTER_OTLP_ENDPOINT";
        private const string OtlpProtocolSetting = "OTEL_EXPORTER_OTLP_PROTOCOL";
        private const string HttpProtobuf = "http/protobuf";
        private const string StatsbeatDisabledSetting = "APPLICATIONINSIGHTS_STATSBEAT_DISABLED";
        private const string AuthoritySetting = "FhirServer:Security:Authentication:Authority";

        private static readonly IReadOnlyDictionary<string, string> SignalPaths = new Dictionary<string, string>
        {
            ["traces"] = "/v1/traces",
            ["metrics"] = "/v1/metrics",
            ["logs"] = "/v1/logs",
        };

        private readonly AzureLocalTestData.SentinelValues _sentinels = new();
        private readonly ComposedServiceRecorder _recorder = new();
        private readonly AzureIngestionSubstitute _azureIngestion = new();
        private readonly ITelemetryChannel _applicationInsightsChannel = Substitute.For<ITelemetryChannel>();
        private readonly JsonObject _selection = AzureLocalTestData.Load(SelectionFile);
        private SubstitutedOtlpCollector _collector;

        [Fact]
        public void TcOtel001_GivenAzureApplicationInsightsSettingsAndNoExporter_WhenComposingTheHost_ThenApplicationInsightsStaysSelected()
        {
            // Arrange
            string[] args = ApplyOverlay("azure-appinsights");

            // Act
            IWebHost host = Track(CreateBuilder(args).Build());

            // Assert
            AssertSelection("azure-appinsights", host);
            Assert.DoesNotContain(_recorder.Services, d => ComposedServiceRecorder.ImplementationTypeNames(d).Any(n => n.Contains("Otlp", StringComparison.OrdinalIgnoreCase)));
            AssertNoOutboundRequests();
            Assert.Empty(_collector.Requests);
            Assert.Empty(_azureIngestion.Requests);
            AssertNoDisclosure(null);
        }

        [Fact]
        public void TcOtel002_GivenAzureMonitorOpenTelemetrySettingsAndNoExporter_WhenComposingTheHost_ThenAzureMonitorStaysSelectedWithTheServiceName()
        {
            // Arrange
            string[] args = ApplyOverlay("azure-monitor-otel");
            Environment.Set(StatsbeatDisabledSetting, "true"); // Azure Monitor SDK self-telemetry (statsbeat) boundary: off, it has no transport seam.

            using (SubstituteAzureVmMetadataBoundary())
            {
                // Act
                IWebHost host = Track(CreateBuilder(args).Build());

                // Assert
                AssertSelection("azure-monitor-otel", host);
                Assert.DoesNotContain(_recorder.Services, d => ComposedServiceRecorder.ImplementationTypeNames(d).Any(n => n.Contains("Otlp", StringComparison.OrdinalIgnoreCase)));
                AssertNoOutboundRequests();
                Assert.Empty(_collector.Requests);
                AssertNoDisclosure(null);
            }
        }

        [Fact]
        public async Task TcOtel003_GivenOtlpExporterAndCollectorEndpoint_WhenServingMetadataAndDisposing_ThenTelemetryIsExportedOnlyToTheCollector()
        {
            // Arrange
            string[] args = ApplyOverlay("local-otlp");
            Environment.Set(OtlpProtocolSetting, HttpProtobuf); // Precondition: OTLP transport is http/protobuf.
            _collector = new SubstitutedOtlpCollector(CollectorBehavior("acceptAll"));
            IWebHost host = CreateBuilder(args).Build();
            JsonObject collectorFile = AzureLocalTestData.Load(CollectorResponsesFile);

            try
            {
                // Act
                await host.StartAsync(TestContext.Current.CancellationToken);
                HttpResponseMessage response = await SendAsync(host, "metadata");

                // Assert (host running)
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                AssertSelection("local-otlp", host);
                AssertLocalEnvironmentProbes(GetConfiguration(host));
            }
            finally
            {
                // Disposal shuts the providers down, which flushes traces, metrics and logs to the exporters.
                host.Dispose();
            }

            // Assert (after the flush)
            IReadOnlyList<SubstitutedOtlpCollector.CollectorRequest> received = _collector.Requests;
            IReadOnlyList<string> expectedPaths = AzureLocalTestData.ReadStrings(collectorFile["expectedPaths"]);
            string expectedHost = collectorFile["expectedHost"].GetValue<string>();
            Assert.Contains(received, r => expectedPaths.Contains(r.Path, StringComparer.Ordinal));
            Assert.All(received, r => Assert.Equal(expectedHost, r.HostAndPort, ignoreCase: true));
            Assert.All(received, r => Assert.Contains(r.ClientName, SubstitutedOtlpCollector.ExporterClientNames));
            AssertCollectorHostsAllowed(received);
            AssertNoForbiddenHosts();
            AssertNoOutboundRequestsExceptIssuerDiscovery();
            Assert.Empty(_azureIngestion.Requests);
            string collectorHost = new Uri(ExpectedOtlpEndpoint("local-otlp")).Host;
            Assert.DoesNotContain(Composer.Logs.Records, record => record.Contains(collectorHost, StringComparison.OrdinalIgnoreCase));
            AssertNoDisclosure(null, _sentinels.All.ToArray());
        }

        [Fact]
        public void TcOtel004_GivenLowercaseOtlpExporterValue_WhenComposingTheHost_ThenOtlpIsSelected()
        {
            // Arrange
            string[] args = ApplyOverlay("local-otlp-lowercase");
            Environment.Set(OtlpProtocolSetting, HttpProtobuf); // Precondition: as TC-OTEL-003 (no request sent).
            _collector = new SubstitutedOtlpCollector(CollectorBehavior("acceptAll"));

            // Act
            IWebHost host = Track(CreateBuilder(args).Build());

            // Assert
            AssertSelection("local-otlp-lowercase", host);
            AssertLocalEnvironmentProbes(GetConfiguration(host));
            AssertNoForbiddenHosts();
            AssertNoOutboundRequests();
            AssertNoDisclosure(null, _sentinels.All.ToArray());
        }

        [Fact]
        public async Task TcOtel005_GivenExporterNone_WhenRequestingMetadata_ThenTheHostServesWithoutAnyTelemetryExporter()
        {
            // Arrange
            string[] args = ApplyOverlay("local-none");
            IWebHost host = Track(CreateBuilder(args).Build());
            await host.StartAsync(TestContext.Current.CancellationToken);

            // Act
            HttpResponseMessage response = await SendAsync(host, "metadata");

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/fhir+json", response.Content.Headers.ContentType?.MediaType);
            JsonNode body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.Equal("CapabilityStatement", body["resourceType"]?.GetValue<string>());
            Assert.Equal("4.0.1", body["fhirVersion"]?.GetValue<string>());

            AssertSelection("local-none", host);
            AssertNoTelemetryExporters(host);
            Assert.Null(host.Services.GetService<LoggerProvider>());
            AssertLocalEnvironmentProbes(GetConfiguration(host));

            Assert.Empty(_collector.Requests);
            Assert.Empty(_azureIngestion.Requests);
            AssertNoForbiddenHosts();
            AssertNoOutboundRequestsExceptIssuerDiscovery();
            AssertNoDisclosure(null, _sentinels.All.ToArray());
        }

        [Theory]
        [InlineData("local-otlp-missing-endpoint")]
        [InlineData("local-otlp-blank-endpoint")]
        public void TcOtel006_GivenOtlpWithoutAUsableEndpoint_WhenComposingTheHost_ThenStartupFailsNamingTheEndpointSetting(string overlay)
        {
            // Arrange
            string[] args = ApplyOverlay(overlay);

            // Act
            Exception exception = Record.Exception(() => Track(CreateBuilder(args).Build()));

            // Assert
            AssertStartupFailure(overlay, exception);
            AssertNoTelemetryRegistered();
            AssertLocalEnvironmentProbes(Composer.LastConfiguration);
            AssertNoForbiddenHosts();
            AssertNoOutboundRequests();
            Assert.Empty(_collector.Requests);
            AssertNoDisclosure(exception, _sentinels.All.ToArray());
        }

        [Fact]
        public void TcOtel007_GivenAnUnknownExporterValue_WhenComposingTheHost_ThenStartupFailsWithoutEchoingTheValue()
        {
            // Arrange
            string[] args = ApplyOverlay("invalid-exporter");

            // Act
            Exception exception = Record.Exception(() => Track(CreateBuilder(args).Build()));

            // Assert
            AssertStartupFailure("invalid-exporter", exception);
            AssertNoTelemetryRegistered();
            AssertNoForbiddenHosts();
            AssertNoOutboundRequests();
            Assert.Empty(_collector.Requests);
            AssertNoDisclosure(exception, _sentinels.All.ToArray());
        }

        [Fact]
        public void TcOtel008_GivenOtlpWithLeftoverAzureTelemetrySettings_WhenComposingTheHost_ThenNoAzureTelemetryIsRegistered()
        {
            // Arrange
            string[] args = ApplyOverlay("local-otlp-with-azure-settings");
            _collector = new SubstitutedOtlpCollector(CollectorBehavior("acceptAll"));

            // Act
            IWebHost host = Track(CreateBuilder(args).Build());

            // Assert
            AssertSelection("local-otlp-with-azure-settings", host);
            Assert.Null(host.Services.GetService<Microsoft.ApplicationInsights.TelemetryClient>());
            Assert.Null(host.Services.GetService<Microsoft.ApplicationInsights.Extensibility.TelemetryConfiguration>());
            AssertNoForbiddenHosts();
            Assert.DoesNotContain(AllObservedHosts(), h => HostOnly(h).Equals("ingest.baseline.test", StringComparison.OrdinalIgnoreCase));
            Assert.Empty(_azureIngestion.Requests);
            AssertNoOutboundRequests();
            AssertNoDisclosure(null, _sentinels.All.ToArray());
        }

        [Fact]
        public void TcOtel009_GivenOtlpAndPrometheusMetrics_WhenComposingTheHost_ThenThePrometheusServerIsStillRegistered()
        {
            // Arrange
            string[] args = ApplyOverlay("local-otlp-prometheus");
            _collector = new SubstitutedOtlpCollector(CollectorBehavior("acceptAll"));

            // Act (compose only; the host is not started)
            IWebHost host = Track(CreateBuilder(args).Build());

            // Assert
            JsonObject expected = _selection["selections"]["local-otlp-prometheus"].AsObject();
            string prometheusType = expected["prometheusHostedService"].GetValue<string>();
            Assert.Single(_recorder.Services, d => d.ServiceType == typeof(IHostedService) && d.ImplementationType?.FullName == prometheusType);
            PrometheusMetricsConfig prometheus = host.Services.GetRequiredService<IOptions<PrometheusMetricsConfig>>().Value;
            Assert.True(prometheus.Enabled);
            Assert.Equal(expected["prometheusPath"].GetValue<string>(), prometheus.Path);
            AssertSelection("local-otlp-prometheus", host);
            AssertNoForbiddenHosts();
            AssertNoOutboundRequests();
            AssertNoDisclosure(null, _sentinels.All.ToArray());
        }

        [Fact]
        public async Task TcOtel010_GivenTheCollectorIsUnavailable_WhenServingMetadata_ThenRequestsSucceedAndTelemetryIsNotRedirected()
        {
            // Arrange
            string[] args = ApplyOverlay("local-otlp");
            Environment.Set(OtlpProtocolSetting, HttpProtobuf); // Precondition: as TC-OTEL-003.
            _collector = new SubstitutedOtlpCollector(CollectorBehavior("unavailable"));
            IWebHost host = CreateBuilder(args).Build();
            JsonObject collectorFile = AzureLocalTestData.Load(CollectorResponsesFile);
            Exception disposal;

            try
            {
                await host.StartAsync(TestContext.Current.CancellationToken);

                // Act
                for (int i = 0; i < 3; i++)
                {
                    HttpResponseMessage response = await SendAsync(host, "metadata");

                    // Assert (each request)
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    JsonNode body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
                    Assert.Equal("CapabilityStatement", body["resourceType"]?.GetValue<string>());
                }

                Assert.Null(host.Services.GetService<Microsoft.ApplicationInsights.TelemetryClient>());
                AssertSelection("local-otlp", host);
            }
            finally
            {
                disposal = Record.Exception(host.Dispose);
            }

            // Assert (after the flush against the unavailable collector)
            Assert.Null(disposal);
            IReadOnlyList<SubstitutedOtlpCollector.CollectorRequest> received = _collector.Requests;
            Assert.NotEmpty(received);
            Assert.All(received, r => Assert.Equal(collectorFile["expectedHost"].GetValue<string>(), r.HostAndPort, ignoreCase: true));
            AssertCollectorHostsAllowed(received);
            AssertNoForbiddenHosts();
            Assert.Empty(_azureIngestion.Requests);
            Assert.DoesNotContain(_recorder.Services, d => ComposedServiceRecorder.ImplementationTypeNames(d).Any(n => n.Contains("ApplicationInsights", StringComparison.OrdinalIgnoreCase) || n.Contains("AzureMonitor", StringComparison.OrdinalIgnoreCase)));
            AssertNoOutboundRequestsExceptIssuerDiscovery();
            AssertNoDisclosure(null, _sentinels.All.ToArray());
        }

        private string[] ApplyOverlay(string overlay)
        {
            // A collector substitute is wired in every case, so any OTLP export attempt is observed instead of reaching a network.
            _collector ??= new SubstitutedOtlpCollector(CollectorBehavior("acceptAll"));
            return AzureLocalTestData.ApplyOverlay(Environment, OverlaysFile, overlay, _sentinels);
        }

        private static JsonObject CollectorBehavior(string name)
        {
            return AzureLocalTestData.Load(CollectorResponsesFile)[name].AsObject();
        }

        /// <summary>
        /// The production builder (<see cref="R4HostComposer.CreateBuilder"/>) plus the telemetry boundary substitutions. The recorder is
        /// registered last, so it wraps <c>Startup.ConfigureServices</c> directly and records before any test substitution.
        /// </summary>
        private IWebHostBuilder CreateBuilder(string[] args)
        {
            IWebHostBuilder builder = Composer.CreateBuilder(args).ConfigureTestServices(SubstituteTelemetryBoundaries);
#pragma warning disable CS0612, CS0618 // See ComposedServiceRecorder.
            return builder.ConfigureServices(services => services.AddSingleton<IStartupConfigureServicesFilter>(_recorder));
#pragma warning restore CS0612, CS0618
        }

        private void SubstituteTelemetryBoundaries(IServiceCollection services)
        {
            // OTLP Collector boundary: the production exporters' HTTP clients reach only the substituted collector.
            // PostConfigure runs after the composer's ConfigureAll, so these named clients do not reach the identity substitute.
            foreach (string clientName in SubstitutedOtlpCollector.ExporterClientNames)
            {
                services.PostConfigure<HttpClientFactoryOptions>(clientName, options => options.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = _collector.CreateHandler(clientName)));
            }

            // Application Insights ingestion boundary (Azure branch only): the channel is substituted; delivery is UNVERIFIED.
            if (services.Any(d => d.ServiceType == typeof(ITelemetryChannel)))
            {
                services.RemoveAll<ITelemetryChannel>();
                services.AddSingleton(_applicationInsightsChannel);

                // The SDK's live-metrics (QuickPulse) client and Azure instance-metadata (IMDS) heartbeat open their own HTTP clients
                // with no transport seam, so these two Application Insights boundaries are switched off in the test; they are UNVERIFIED.
                services.PostConfigure<ApplicationInsightsServiceOptions>(options =>
                {
                    options.EnableQuickPulseMetricStream = false;
                    options.EnableAzureInstanceMetadataTelemetryModule = false;
                });
            }

            // Azure Monitor ingestion boundary (Azure branch only): the exporter transport is substituted; delivery is UNVERIFIED.
            if (services.Any(d => d.ServiceType.FullName?.Contains("AzureMonitor", StringComparison.Ordinal) == true
                || ComposedServiceRecorder.ImplementationTypeNames(d).Any(n => n.Contains("AzureMonitor", StringComparison.Ordinal))))
            {
                services.PostConfigure<AzureMonitorOptions>(options => options.Transport = new HttpClientTransport(new HttpClient(_azureIngestion, disposeHandler: false)));
            }
        }

        private async Task<HttpResponseMessage> SendAsync(IWebHost host, string requestKey)
        {
            JsonNode request = AzureLocalTestData.Load(RequestsFile)["requests"][requestKey];
            TestServer server = host.GetTestServer();
            server.BaseAddress = new Uri("http://localhost/");
            HttpClient client = server.CreateClient();

            var message = new HttpRequestMessage(new HttpMethod(request["method"].GetValue<string>()), request["path"].GetValue<string>().TrimStart('/'));
            foreach (KeyValuePair<string, JsonNode> header in request["headers"].AsObject())
            {
                message.Headers.TryAddWithoutValidation(header.Key, header.Value.GetValue<string>());
            }

            return await client.SendAsync(message, TestContext.Current.CancellationToken);
        }

        /// <summary>
        /// Asserts <c>selections.&lt;overlay&gt;</c> of <c>telemetry-selection.expected.json</c> against the recorded service collection and the
        /// composed providers.
        /// </summary>
        private void AssertSelection(string overlay, IWebHost host)
        {
            JsonObject expected = _selection["selections"][overlay].AsObject();
            IReadOnlyList<ServiceDescriptor> services = _recorder.Services;

            // The record is the production composition, taken before any test substitution.
            Assert.DoesNotContain(services, d => !d.IsKeyedService && ReferenceEquals(d.ImplementationInstance, Composer.SqlConnectionBuilder));

            Assert.Equal(expected["appInsights"].GetValue<bool>(), services.Any(d => ImplementationNameContains(d, "ApplicationInsights")));
            Assert.Equal(expected["azureMonitor"].GetValue<bool>(), services.Any(d => ImplementationNameContains(d, "AzureMonitor")));

            var providers = new Dictionary<string, object>
            {
                ["traces"] = host.Services.GetService<TracerProvider>(),
                ["metrics"] = host.Services.GetService<MeterProvider>(),
                ["logs"] = host.Services.GetService<LoggerProvider>(),
            };

            if (expected["otlp"].GetValue<bool>())
            {
                string endpoint = expected["otlpEndpoint"]?.GetValue<string>() ?? GetConfiguration(host)[OtlpEndpointSetting];
                Assert.Equal(endpoint, GetConfiguration(host)[OtlpEndpointSetting]);
                var configured = new Uri(endpoint);
                IReadOnlyList<string> signals = expected["signals"] is JsonArray ? AzureLocalTestData.ReadStrings(expected["signals"]) : SignalPaths.Keys.ToList();
                bool httpProtobuf = string.Equals(GetConfiguration(host)[OtlpProtocolSetting], HttpProtobuf, StringComparison.OrdinalIgnoreCase);

                // 'otlp' = the tracer, meter and logger providers each have an OTLP exporter whose endpoint equals OTEL_EXPORTER_OTLP_ENDPOINT.
                foreach (string signal in SignalPaths.Keys)
                {
                    Assert.Contains(signal, signals);
                    Assert.NotNull(providers[signal]);
                    IReadOnlyList<TelemetryExporterInspector.OtlpExporter> exporters = TelemetryExporterInspector.FindOtlpExporters(providers[signal]);
                    TelemetryExporterInspector.OtlpExporter exporter = Assert.Single(exporters);
                    Assert.True(exporter.Endpoints.Count > 0, TelemetryExporterInspector.Describe(providers[signal]));
                    TestContext.Current.TestOutputHelper?.WriteLine($"{signal}: {exporter}");
                    Assert.All(exporter.Endpoints, uri =>
                    {
                        Assert.Equal(configured.GetLeftPart(UriPartial.Authority), uri.GetLeftPart(UriPartial.Authority), ignoreCase: true);
                        Assert.StartsWith(endpoint.TrimEnd('/'), uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
                        if (httpProtobuf)
                        {
                            Assert.Equal(SignalPaths[signal], uri.AbsolutePath);
                        }
                    });
                }
            }
            else
            {
                Assert.All(providers.Values, provider => Assert.Empty(TelemetryExporterInspector.FindOtlpExporters(provider)));
            }

            if (expected["serviceName"] is JsonValue serviceName)
            {
                TracerProvider tracerProvider = Assert.IsAssignableFrom<TracerProvider>(providers["traces"]);
                Resource resource = tracerProvider.GetResource();
                Assert.Contains(resource.Attributes, a => a.Key == "service.name" && Equals(a.Value, serviceName.GetValue<string>()));
            }
        }

        private void AssertStartupFailure(string row, Exception exception)
        {
            JsonObject expected = _selection["startupFailures"][row].AsObject();
            Assert.NotNull(exception);
            Assert.Equal(expected["exceptionType"].GetValue<string>(), exception.GetType().FullName);

            foreach (string term in AzureLocalTestData.ReadStrings(expected["messageMustContain"]))
            {
                // messageNameRule: Telemetry__Exporter may also be named in its configuration-key form; OTEL_EXPORTER_OTLP_ENDPOINT has only one form.
                bool named = exception.Message.Contains(term, StringComparison.Ordinal)
                    || (term == "Telemetry__Exporter" && exception.Message.Contains("Telemetry:Exporter", StringComparison.Ordinal));
                Assert.True(named, $"The startup failure must name '{term}'.");
            }

            List<string> texts = Flatten(exception).Select(e => e.Message).Concat(Composer.Logs.Records).ToList();
            foreach (string forbidden in AzureLocalTestData.ReadStrings(expected["messageMustNotContain"]))
            {
                Assert.DoesNotContain(texts, text => text.Contains(forbidden, StringComparison.Ordinal));
            }
        }

        /// <summary>
        /// Startup stopped before any exporter or client was created, and nothing fell back to Azure telemetry.
        /// </summary>
        private void AssertNoTelemetryRegistered()
        {
            IReadOnlyList<ServiceDescriptor> services = _recorder.Services;
            Assert.DoesNotContain(services, d => ImplementationNameContains(d, "ApplicationInsights") || ImplementationNameContains(d, "AzureMonitor") || ImplementationNameContains(d, "Otlp"));
            Assert.DoesNotContain(services, d => d.ServiceType == typeof(TracerProvider) || d.ServiceType == typeof(MeterProvider) || d.ServiceType == typeof(LoggerProvider));
            Assert.DoesNotContain(services, d => d.ServiceType == typeof(Microsoft.ApplicationInsights.Extensibility.TelemetryConfiguration) || d.ServiceType == typeof(ITelemetryChannel));
            Assert.Empty(_applicationInsightsChannel.ReceivedCalls());
            Assert.Empty(_azureIngestion.Requests);
        }

        /// <summary>
        /// Like <see cref="SecretsConfigurationTestBase.AssertNoOutboundRequests"/>, for cases that serve <c>GET /metadata</c> on the Azure Local base.
        /// Spec deviation D-1 (recorded in verification-summary.md, re-freeze recommended): with <c>EnableAadSmartOnFhirProxy=false</c> the
        /// existing <c>SecurityProvider</c> resolves the OAuth endpoints of the configured authority for the CapabilityStatement, so the
        /// request reaches the mocked identity-discovery boundary. Only that exact request is tolerated: GET of the configured authority's
        /// <c>/.well-known/openid-configuration</c>, through the identity substitute (never the network). Everything else stays strict.
        /// </summary>
        private void AssertNoOutboundRequestsExceptIssuerDiscovery()
        {
            Assert.Empty(OutboundRequestTripwire.Instance.HttpRequests);
            Assert.Equal(0, OutboundRequestTripwire.Instance.SqlConnectionOpens);
            Assert.Empty(Composer.SqlConnectionBuilder.ReceivedCalls());
            Assert.Empty(Composer.ExportClientInitializer.ReceivedCalls());
            Assert.Empty(Composer.IntegrationClientInitializer.ReceivedCalls());

            var authority = new Uri(Composer.LastConfiguration[AuthoritySetting]);
            string issuerDiscovery = $"GET {authority.Host}{authority.AbsolutePath.TrimEnd('/')}/.well-known/openid-configuration";
            Assert.All(Composer.Identity.Requests, request => Assert.Equal(issuerDiscovery, request));
        }

        /// <summary>
        /// Azure VM metadata (IMDS, <c>169.254.169.254</c>) boundary of the Azure Monitor distro's VM resource detector: the SDK's own static
        /// request seam (<c>AzureVmMetaDataRequestor.GetAzureVmMetaDataResponse</c>) answers "not on a VM" for the duration of a case
        /// (Azure branch only) and is restored afterwards.
        /// </summary>
        private static IDisposable SubstituteAzureVmMetadataBoundary()
        {
            PropertyInfo seam = typeof(AzureMonitorOptions).Assembly
                .GetType("OpenTelemetry.Resources.Azure.AzureVmMetaDataRequestor", throwOnError: true)
                .GetProperty("GetAzureVmMetaDataResponse", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(seam);

            object original = seam.GetValue(null);
            Delegate notOnAVm = Expression.Lambda(seam.PropertyType, Expression.Constant(null, seam.PropertyType.GetGenericArguments()[0])).Compile();
            seam.SetValue(null, notOnAVm);
            return new Restorer(() => seam.SetValue(null, original));
        }

        private void AssertLocalEnvironmentProbes(IConfiguration configuration)
        {
            Assert.NotNull(configuration);
            JsonObject forbidden = AzureLocalTestData.Load(TripwireHostsFile)["forbiddenOnAzureLocalPaths"].AsObject();
            foreach (string probe in AzureLocalTestData.ReadStrings(forbidden["environmentProbes"]))
            {
                Assert.Null(configuration[probe]);
            }
        }

        private void AssertCollectorHostsAllowed(IEnumerable<SubstitutedOtlpCollector.CollectorRequest> requests)
        {
            IReadOnlyList<string> allowed = AzureLocalTestData.ReadStrings(AzureLocalTestData.Load(TripwireHostsFile)["allowedOnAzureLocalPaths"][SectionKey]);
            Assert.All(requests, r => Assert.Contains(r.HostAndPort, allowed, StringComparer.OrdinalIgnoreCase));

            // Execution evidence (names only; no payload, header or configuration value).
            foreach (IGrouping<string, SubstitutedOtlpCollector.CollectorRequest> group in requests.GroupBy(r => $"{r.ClientName} {r.Method} {r.HostAndPort}{r.Path} {r.ContentType}"))
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"substituted collector received: {group.Key} x{group.Count()}");
            }

            foreach (string request in Composer.Identity.Requests.Distinct())
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"substituted identity discovery received: {request}");
            }
        }

        /// <summary>
        /// Rule R3: no observed request, real or substituted, went to a forbidden host or suffix of <c>outbound-tripwire.hosts.json</c>.
        /// </summary>
        private void AssertNoForbiddenHosts()
        {
            JsonObject forbidden = AzureLocalTestData.Load(TripwireHostsFile)["forbiddenOnAzureLocalPaths"].AsObject();
            IReadOnlyList<string> exactHosts = AzureLocalTestData.ReadStrings(forbidden["exactHosts"]);
            IReadOnlyList<string> suffixes = AzureLocalTestData.ReadStrings(forbidden["suffixes"]);

            foreach (string host in AllObservedHosts())
            {
                string hostOnly = HostOnly(host);
                Assert.DoesNotContain(exactHosts, e => string.Equals(e, host, StringComparison.OrdinalIgnoreCase) || string.Equals(e, hostOnly, StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(suffixes, s => string.Equals(hostOnly, s, StringComparison.OrdinalIgnoreCase) || hostOnly.EndsWith("." + s, StringComparison.OrdinalIgnoreCase));
            }
        }

        private IEnumerable<string> AllObservedHosts()
        {
            return OutboundRequestTripwire.Instance.HttpRequests.Select(r => r.Host)
                .Concat(_collector?.Requests.Select(r => r.HostAndPort) ?? Enumerable.Empty<string>())
                .Concat(Composer.Identity.Requests.Select(r => r.Split(' ')[1].Split('/')[0]))
                .Concat(_azureIngestion.Requests)
                .Where(h => !string.IsNullOrEmpty(h))
                .ToList();
        }

        private static string HostOnly(string hostAndPort)
        {
            int colon = hostAndPort.LastIndexOf(':');
            return colon < 0 ? hostAndPort : hostAndPort.Substring(0, colon);
        }

        private static bool ImplementationNameContains(ServiceDescriptor descriptor, string name)
        {
            return ComposedServiceRecorder.ImplementationTypeNames(descriptor).Any(n => n.Contains(name, StringComparison.OrdinalIgnoreCase));
        }

        private string ExpectedOtlpEndpoint(string overlay)
        {
            return _selection["selections"][overlay]["otlpEndpoint"].GetValue<string>();
        }

        private sealed class Restorer : IDisposable
        {
            private readonly Action _restore;

            public Restorer(Action restore)
            {
                _restore = restore;
            }

            public void Dispose()
            {
                _restore();
            }
        }

        /// <summary>
        /// Substitute for Application Insights / Azure Monitor ingestion at the Azure SDK transport (Azure branch only). Records hosts only.
        /// </summary>
        private sealed class AzureIngestionSubstitute : HttpMessageHandler
        {
            private readonly ConcurrentQueue<string> _requests = new();

            public IReadOnlyList<string> Requests => _requests.ToList();

            protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                _requests.Enqueue($"{request.RequestUri.Host}:{request.RequestUri.Port}");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"itemsReceived\":0,\"itemsAccepted\":0,\"errors\":[]}", Encoding.UTF8, "application/json"),
                    RequestMessage = request,
                };
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return Task.FromResult(Send(request, cancellationToken));
            }
        }
    }
}
