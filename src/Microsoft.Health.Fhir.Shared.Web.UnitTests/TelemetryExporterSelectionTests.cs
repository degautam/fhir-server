// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Shared.Web.UnitTests
{
    /// <summary>
    /// Exporter selection from <c>Telemetry:Exporter</c> (<c>Telemetry__Exporter</c>) and <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>.
    /// Synthetic values only; the endpoint hosts use the reserved <c>.test</c> domain.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.TelemetryOtlp)]
    public class TelemetryExporterSelectionTests
    {
        private const string ExporterKey = "Telemetry:Exporter";
        private const string EndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
        private const string CollectorEndpoint = "https://otel-collector.unit.test:4317";
        private const string SentinelExporter = "BASELINE-SENTINEL-EXPORTER-zipkin";
        private const string SentinelEndpoint = "BASELINE-SENTINEL-ENDPOINT";

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void GivenExporterIsNotSet_WhenReading_ThenNotSetIsReturnedSoTheAzureProviderSelectionApplies(string value)
        {
            IConfiguration configuration = Build((ExporterKey, value), (EndpointKey, null));

            Assert.Equal(TelemetryExporter.NotSet, TelemetryExporterSelection.Read(configuration));
        }

        [Theory]
        [InlineData("Otlp")]
        [InlineData("otlp")]
        [InlineData("OTLP")]
        [InlineData(" Otlp ")]
        public void GivenOtlpWithAnEndpoint_WhenReading_ThenOtlpIsReturnedWhateverTheCase(string value)
        {
            IConfiguration configuration = Build((ExporterKey, value), (EndpointKey, CollectorEndpoint));

            Assert.Equal(TelemetryExporter.Otlp, TelemetryExporterSelection.Read(configuration));
        }

        [Theory]
        [InlineData("http://otel-collector.unit.test:4318")]
        [InlineData("https://otel-collector.observability.svc.cluster.local:4317")]
        public void GivenOtlpWithAnHttpOrHttpsEndpoint_WhenReading_ThenOtlpIsReturned(string endpoint)
        {
            IConfiguration configuration = Build((ExporterKey, "Otlp"), (EndpointKey, endpoint));

            Assert.Equal(TelemetryExporter.Otlp, TelemetryExporterSelection.Read(configuration));
        }

        [Theory]
        [InlineData("None", null)]
        [InlineData("none", null)]
        [InlineData("NONE", CollectorEndpoint)]
        public void GivenNone_WhenReading_ThenNoneIsReturnedWithoutRequiringAnEndpoint(string value, string endpoint)
        {
            IConfiguration configuration = Build((ExporterKey, value), (EndpointKey, endpoint));

            Assert.Equal(TelemetryExporter.None, TelemetryExporterSelection.Read(configuration));
        }

        [Theory]
        [InlineData(SentinelExporter)]
        [InlineData("AzureMonitor")]
        [InlineData("ApplicationInsights")]
        [InlineData("0")]
        [InlineData("1")]
        [InlineData("Otlp,None")]
        public void GivenAnUnsupportedExporter_WhenReading_ThenStartupFailsNamingTheSettingWithoutItsValue(string value)
        {
            IConfiguration configuration = Build((ExporterKey, value), (EndpointKey, CollectorEndpoint));

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => TelemetryExporterSelection.Read(configuration));

            Assert.Contains("Telemetry__Exporter", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(value, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("otel-collector.unit.test", exception.Message, StringComparison.Ordinal);
            Assert.Null(exception.InnerException);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(SentinelEndpoint)]
        [InlineData("/" + SentinelEndpoint)]
        [InlineData("ftp://" + SentinelEndpoint + ".unit.test:4317")]
        [InlineData("file:///" + SentinelEndpoint)]
        public void GivenOtlpWithoutAUsableEndpoint_WhenReading_ThenStartupFailsNamingTheEndpointSettingWithoutItsValue(string endpoint)
        {
            IConfiguration configuration = Build((ExporterKey, "Otlp"), (EndpointKey, endpoint));

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => TelemetryExporterSelection.Read(configuration));

            Assert.Contains("OTEL_EXPORTER_OTLP_ENDPOINT", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("BASELINE-SENTINEL", exception.Message, StringComparison.Ordinal);
            Assert.Null(exception.InnerException);
        }

        [Fact]
        public void GivenNoConfiguration_WhenReading_ThenArgumentNullExceptionIsThrown()
        {
            Assert.Throws<ArgumentNullException>(() => TelemetryExporterSelection.Read(null));
        }

        [Fact]
        public void GivenTheEnvironmentVariableForm_WhenReading_ThenItMapsToTheConfigurationKey()
        {
            // Telemetry__Exporter in the environment is Telemetry:Exporter in configuration.
            IConfiguration configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    [ConfigurationPath.Combine("Telemetry", "Exporter")] = "None",
                })
                .Build();

            Assert.Equal(TelemetryExporterSelection.ExporterSettingName, ConfigurationPath.Combine("Telemetry", "Exporter"));
            Assert.Equal("Telemetry__Exporter", TelemetryExporterSelection.ExporterEnvironmentVariableName);
            Assert.Equal(TelemetryExporter.None, TelemetryExporterSelection.Read(configuration));
        }

        private static IConfiguration Build(params (string Key, string Value)[] settings)
        {
            var values = new Dictionary<string, string>();
            foreach ((string key, string value) in settings)
            {
                values[key] = value;
            }

            return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        }
    }
}
