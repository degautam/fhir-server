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
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Core.Features;
using Microsoft.Health.Fhir.Core.Logging.Metrics;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Web;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using OpenTelemetry;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Instrumentation.EventCounters;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

namespace Microsoft.Health.Fhir.Shared.Web.UnitTests
{
    /// <summary>
    /// Telemetry registration in <see cref="Startup"/> when <c>Telemetry:Exporter</c> selects the Azure Local path.
    /// The collector is never contacted: the OTLP HTTP transport is substituted through <see cref="IHttpClientFactory"/>.
    /// Synthetic values only; hosts use the reserved <c>.test</c> domain.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.TelemetryOtlp)]
    public class StartupOtlpTelemetryTests
    {
        private const string AddTelemetryProviderMethodName = "AddTelemetryProvider";
        private const string CollectorHost = "otel-collector.unit.test";
        private const string CollectorEndpoint = "https://otel-collector.unit.test:4318";
        private const string AzureConnectionString = "InstrumentationKey=00000000-0000-0000-0000-00000000d003;IngestionEndpoint=https://ingest.unit.test/";
        private const string FhirServerServiceName = "Microsoft FHIR Server";

        [Theory]
        [InlineData("Otlp")]
        [InlineData("otlp")]
        public void GivenOtlpIsSelected_WhenAddingTelemetryProvider_ThenOpenTelemetryIsRegisteredWithoutAnyAzureTelemetry(string exporter)
        {
            IConfiguration configuration = BuildConfiguration(new Dictionary<string, string>
            {
                ["Telemetry:Exporter"] = exporter,
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = CollectorEndpoint,
            });
            IServiceCollection services = NewServices(configuration);

            InvokeAddTelemetryProvider(configuration, services);

            AssertNoAzureTelemetry(services);
            Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(TracerProvider));
            Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(MeterProvider));
            Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(LoggerProvider));
        }

        [Fact]
        public void GivenOtlpIsSelectedWithLeftoverAzureSettings_WhenAddingTelemetryProvider_ThenNoAzureTelemetryIsRegistered()
        {
            IConfiguration configuration = BuildConfiguration(new Dictionary<string, string>
            {
                ["Telemetry:Exporter"] = "Otlp",
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = CollectorEndpoint,
                ["Telemetry:Provider"] = "OpenTelemetry",
                ["Telemetry:ConnectionString"] = AzureConnectionString,
                ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = AzureConnectionString,
            });
            IServiceCollection services = NewServices(configuration);

            InvokeAddTelemetryProvider(configuration, services);

            AssertNoAzureTelemetry(services);
            Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(TracerProvider));
        }

        [Theory]
        [InlineData("ApplicationInsights")]
        [InlineData("OpenTelemetry")]
        public void GivenNoneIsSelectedWithAzureSettings_WhenAddingTelemetryProvider_ThenNoTelemetryProviderIsRegistered(string provider)
        {
            IConfiguration configuration = BuildConfiguration(new Dictionary<string, string>
            {
                ["Telemetry:Exporter"] = "None",
                ["Telemetry:Provider"] = provider,
                ["Telemetry:ConnectionString"] = AzureConnectionString,
            });
            IServiceCollection services = NewServices(configuration);

            InvokeAddTelemetryProvider(configuration, services);

            AssertNoAzureTelemetry(services);
            Assert.DoesNotContain(services, descriptor => IsTypeNamed(descriptor, "OpenTelemetry"));
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(TracerProvider));
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(MeterProvider));
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(LoggerProvider));
        }

        [Theory]
        [InlineData("BASELINE-SENTINEL-EXPORTER-zipkin", "https://otel-collector.unit.test:4318", "Telemetry__Exporter")]
        [InlineData("Otlp", null, "OTEL_EXPORTER_OTLP_ENDPOINT")]
        [InlineData("Otlp", "   ", "OTEL_EXPORTER_OTLP_ENDPOINT")]
        public void GivenAnInvalidSelection_WhenAddingTelemetryProvider_ThenStartupFailsWithoutRegisteringAnyTelemetry(string exporter, string endpoint, string expectedSettingName)
        {
            IConfiguration configuration = BuildConfiguration(new Dictionary<string, string>
            {
                ["Telemetry:Exporter"] = exporter,
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint,
                ["Telemetry:Provider"] = "ApplicationInsights",
                ["Telemetry:ConnectionString"] = AzureConnectionString,
            });
            IServiceCollection services = NewServices(configuration);

            TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() => InvokeAddTelemetryProvider(configuration, services));

            InvalidOperationException inner = Assert.IsType<InvalidOperationException>(exception.InnerException);
            Assert.Contains(expectedSettingName, inner.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("BASELINE-SENTINEL", inner.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(CollectorHost, inner.Message, StringComparison.Ordinal);
            AssertNoAzureTelemetry(services);
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(TracerProvider));
        }

        [Fact]
        public void GivenExporterIsEmpty_WhenAddingTelemetryProvider_ThenTheApplicationInsightsProviderIsRegisteredAsBefore()
        {
            IConfiguration configuration = BuildConfiguration(new Dictionary<string, string>
            {
                ["Telemetry:Exporter"] = string.Empty,
                ["Telemetry:Provider"] = "ApplicationInsights",
                ["Telemetry:ConnectionString"] = AzureConnectionString,
            });
            IServiceCollection services = NewServices(configuration);

            InvokeAddTelemetryProvider(configuration, services);

            Assert.Contains(services, descriptor => descriptor.ImplementationType != null && descriptor.ImplementationType.FullName.Contains("ApplicationInsights", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(TracerProvider));
        }

        [Fact]
        public void GivenOtlpIsSelected_WhenAddingTelemetryProvider_ThenSqlClientConnectionPoolMetricsAreEnabled()
        {
            IConfiguration configuration = OtlpConfiguration();
            IServiceCollection services = NewServices(configuration);

            InvokeAddTelemetryProvider(configuration, services);

            Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IConfigureOptions<EventCountersInstrumentationOptions>));
        }

        [Theory]
        [InlineData(null, FhirServerServiceName)]
        [InlineData("   ", FhirServerServiceName)]
        [InlineData("fhir-r4", "fhir-r4")]
        public void GivenOtlpIsSelected_WhenTheTracerProviderIsBuilt_ThenTheResourceCarriesTheServiceNameAndInstance(string configuredServiceName, string expectedServiceName)
        {
            IConfiguration configuration = OtlpConfiguration(("OTEL_SERVICE_NAME", configuredServiceName));
            IServiceCollection services = NewServices(configuration);
            InvokeAddTelemetryProvider(configuration, services);

            using ServiceProvider provider = services.BuildServiceProvider();
            TracerProvider tracerProvider = provider.GetRequiredService<TracerProvider>();
            Dictionary<string, object> attributes = tracerProvider.GetResource().Attributes.ToDictionary(attribute => attribute.Key, attribute => attribute.Value);

            Assert.Equal(expectedServiceName, attributes["service.name"]);
            Assert.Equal(Environment.MachineName, attributes["service.instance.id"]);
        }

        [Fact]
        public void GivenOtlpIsSelected_WhenRequestTracingIsConfigured_ThenHealthProbesAreFilteredAndOperationNamesAreEnriched()
        {
            IConfiguration configuration = OtlpConfiguration();
            IServiceCollection services = NewServices(configuration);
            InvokeAddTelemetryProvider(configuration, services);

            using ServiceProvider provider = services.BuildServiceProvider();
            AspNetCoreTraceInstrumentationOptions options = provider.GetRequiredService<IOptionsMonitor<AspNetCoreTraceInstrumentationOptions>>().Get(Options.DefaultName);

            Assert.True(options.RecordException);
            Assert.NotNull(options.Filter);
            Assert.False(options.Filter(NewHttpContext("GET", "/health/check")));
            Assert.False(options.Filter(NewHttpContext("GET", "/HEALTH/CHECK")));
            Assert.True(options.Filter(NewHttpContext("GET", "/metadata")));
            Assert.True(options.Filter(NewHttpContext("GET", "/Patient/123")));

            HttpContext httpContext = NewHttpContext("GET", "/Patient/123");
            httpContext.Request.RouteValues["controller"] = "Fhir";
            httpContext.Request.RouteValues["action"] = "Read";
            httpContext.Request.RouteValues["typeParameter"] = "Patient";
            httpContext.Request.RouteValues["idParameter"] = "123";
            httpContext.Request.Headers.UserAgent = "unit-test-agent";
            using var activity = new System.Diagnostics.Activity("unit-test");

            options.EnrichWithHttpRequest(activity, httpContext.Request);
            options.EnrichWithHttpResponse(activity, httpContext.Response);

            Assert.Equal("unit-test-agent", activity.GetTagItem("user_agent")?.ToString());
            Assert.Equal("GET Fhir/Read [idParameter/typeParameter]", activity.GetTagItem("operation_Name"));
        }

        [Fact]
        public void GivenOtlpOverHttpProtobuf_WhenALogIsWritten_ThenItIsExportedOnlyToTheConfiguredCollector()
        {
            IConfiguration configuration = OtlpConfiguration(("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"));
            var handler = new RecordingHandler();
            IHttpClientFactory httpClientFactory = Substitute.For<IHttpClientFactory>();
            var clientNames = new ConcurrentQueue<string>();
            httpClientFactory.CreateClient(Arg.Any<string>()).Returns(call =>
            {
                clientNames.Enqueue(call.Arg<string>());
                return new HttpClient(handler, disposeHandler: false);
            });

            IServiceCollection services = NewServices(configuration);
            services.AddLogging();
            services.AddSingleton(httpClientFactory);
            services.AddSingleton(Substitute.For<IFailureMetricHandler>());
            InvokeAddTelemetryProvider(configuration, services);

            using (ServiceProvider provider = services.BuildServiceProvider())
            {
                ILogger logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.Health.Fhir.UnitTests");
                logger.LogInformation("Synthetic log record {Value}.", 42);

                Assert.True(provider.GetRequiredService<LoggerProvider>().ForceFlush(10000));
            }

            Assert.Contains("OtlpLogExporter", clientNames);
            Assert.Contains(handler.Requests, request => request.Host == CollectorHost && request.Port == 4318 && request.AbsolutePath == "/v1/logs");
            Assert.All(handler.Requests, request => Assert.Equal(CollectorHost, request.Host));
        }

        [Fact]
        public void GivenOtlpAndPrometheusAreEnabled_WhenConfiguringServices_ThenPrometheusIsStillRegisteredAndNoAzureTelemetryIs()
        {
            IConfiguration configuration = BuildConfiguration(new Dictionary<string, string>
            {
                ["DataStore"] = KnownDataStores.SqlServer,
                ["SqlServer:ConnectionString"] = "Server=mssql.unit.test;Initial Catalog=fhir;Integrated Security=true;Encrypt=True",
                ["FhirServer:Security:Enabled"] = "false",
                ["TaskHosting:Enabled"] = "false",
                ["PrometheusMetrics:enabled"] = "true",
                ["PrometheusMetrics:port"] = "0",
                ["PrometheusMetrics:path"] = "/metrics",
                ["PrometheusMetrics:systemMetrics"] = "false",
                ["Telemetry:Exporter"] = "Otlp",
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = CollectorEndpoint,
            });
            IServiceCollection services = NewServices(configuration);
            services.AddLogging();
            services.AddSingleton(Substitute.For<IHostApplicationLifetime>());

            new Startup(configuration).ConfigureServices(services);

            Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IHostedService) && descriptor.ImplementationType?.FullName == "Microsoft.Health.Fhir.Web.PrometheusMetricsServer");
            AssertNoAzureTelemetry(services);
            Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(TracerProvider));
        }

        private static IConfiguration OtlpConfiguration(params (string Key, string Value)[] additionalSettings)
        {
            var settings = new Dictionary<string, string>
            {
                ["Telemetry:Exporter"] = "Otlp",
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = CollectorEndpoint,
            };

            foreach ((string key, string value) in additionalSettings)
            {
                settings[key] = value;
            }

            return BuildConfiguration(settings);
        }

        private static IConfiguration BuildConfiguration(Dictionary<string, string> settings)
        {
            return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        }

        private static IServiceCollection NewServices(IConfiguration configuration)
        {
            // The OTLP exporter reads its OTEL_EXPORTER_OTLP_* settings from the host's IConfiguration, as in production.
            IServiceCollection services = new ServiceCollection();
            services.AddSingleton(configuration);
            return services;
        }

        private static void InvokeAddTelemetryProvider(IConfiguration configuration, IServiceCollection services)
        {
            var startup = new Startup(configuration);
            MethodInfo addTelemetryProviderMethod = typeof(Startup).GetMethod(AddTelemetryProviderMethodName, BindingFlags.NonPublic | BindingFlags.Instance);
            addTelemetryProviderMethod.Invoke(startup, new object[] { services });
        }

        private static void AssertNoAzureTelemetry(IServiceCollection services)
        {
            // The operation-name log enricher (AzureMonitorOpenTelemetryLogEnricher, no Azure dependency) is added through
            // OpenTelemetryLoggerOptions, never as its own registration, so it does not appear here.
            Assert.DoesNotContain(services, descriptor => IsTypeNamed(descriptor, "ApplicationInsights"));
            Assert.DoesNotContain(services, descriptor => IsTypeNamed(descriptor, "AzureMonitor"));
        }

        private static bool IsTypeNamed(ServiceDescriptor descriptor, string name)
        {
            return Contains(descriptor.ServiceType, name)
                || Contains(descriptor.ImplementationType, name)
                || Contains(descriptor.ImplementationInstance?.GetType(), name);
        }

        private static bool Contains(Type type, string name)
        {
            return type?.FullName != null && type.FullName.Contains(name, StringComparison.OrdinalIgnoreCase);
        }

        private static HttpContext NewHttpContext(string method, string path)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Method = method;
            httpContext.Request.Path = path;
            return httpContext;
        }

        private sealed class RecordingHandler : HttpMessageHandler
        {
            public ConcurrentQueue<Uri> Requests { get; } = new ConcurrentQueue<Uri>();

            protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Enqueue(request.RequestUri);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Array.Empty<byte>()),
                };
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return Task.FromResult(Send(request, cancellationToken));
            }
        }
    }
}
