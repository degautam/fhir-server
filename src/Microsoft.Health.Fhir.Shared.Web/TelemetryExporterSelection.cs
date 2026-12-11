// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

#nullable enable

using System;
using EnsureThat;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Health.Fhir.Shared.Web
{
    /// <summary>
    /// The telemetry exporter selected by <c>Telemetry:Exporter</c> (environment variable <c>Telemetry__Exporter</c>).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "Referenced by other assembles via shared projects.")]
    public enum TelemetryExporter
    {
        /// <summary>
        /// <c>Telemetry:Exporter</c> is not set. The existing <c>Telemetry:Provider</c> selection (Application Insights,
        /// OpenTelemetry with Azure Monitor, or none) applies unchanged. This is the Azure default.
        /// </summary>
        NotSet,

        /// <summary>
        /// OpenTelemetry over OTLP to the site's OpenTelemetry Collector at <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> (Azure Local).
        /// No Application Insights or Azure Monitor component is registered.
        /// </summary>
        Otlp,

        /// <summary>
        /// No telemetry exporter of any kind (Azure Local site without a collector).
        /// </summary>
        None,
    }

    /// <summary>
    /// Reads and validates the telemetry exporter selection at startup.
    /// </summary>
    /// <remarks>
    /// Values are matched case-insensitively. Error messages name the setting but never echo its value,
    /// so a misplaced secret or an endpoint is never written to logs.
    /// </remarks>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "Referenced by other assembles via shared projects.")]
    public static class TelemetryExporterSelection
    {
        /// <summary>
        /// The configuration key that selects the exporter.
        /// </summary>
        public const string ExporterSettingName = "Telemetry:Exporter";

        /// <summary>
        /// The environment variable form of <see cref="ExporterSettingName"/>, as set by the Azure Local Recipe Pack.
        /// </summary>
        public const string ExporterEnvironmentVariableName = "Telemetry__Exporter";

        /// <summary>
        /// The OpenTelemetry Collector endpoint, required when <see cref="TelemetryExporter.Otlp"/> is selected.
        /// </summary>
        public const string OtlpEndpointSettingName = "OTEL_EXPORTER_OTLP_ENDPOINT";

        /// <summary>
        /// The optional OpenTelemetry service name. When it is not set, the service reports as <c>Microsoft FHIR Server</c>.
        /// </summary>
        public const string ServiceNameSettingName = "OTEL_SERVICE_NAME";

        /// <summary>
        /// Reads <c>Telemetry:Exporter</c> and, when it selects OTLP, checks that <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is usable.
        /// </summary>
        /// <param name="configuration">The application configuration.</param>
        /// <returns>The selected exporter; <see cref="TelemetryExporter.NotSet"/> when the setting is missing, empty or whitespace.</returns>
        /// <exception cref="InvalidOperationException">
        /// The setting has a value other than <c>Otlp</c> or <c>None</c>, or <c>Otlp</c> is selected and
        /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is missing, empty or not an absolute <c>http</c> or <c>https</c> URI.
        /// </exception>
        public static TelemetryExporter Read(IConfiguration configuration)
        {
            EnsureArg.IsNotNull(configuration, nameof(configuration));

            string? value = configuration[ExporterSettingName];
            if (string.IsNullOrWhiteSpace(value))
            {
                return TelemetryExporter.NotSet;
            }

            value = value.Trim();

            TelemetryExporter exporter;
            if (string.Equals(value, nameof(TelemetryExporter.Otlp), StringComparison.OrdinalIgnoreCase))
            {
                exporter = TelemetryExporter.Otlp;
            }
            else if (string.Equals(value, nameof(TelemetryExporter.None), StringComparison.OrdinalIgnoreCase))
            {
                exporter = TelemetryExporter.None;
            }
            else
            {
                throw new InvalidOperationException(
                    $"The setting '{ExporterEnvironmentVariableName}' ('{ExporterSettingName}') has an unsupported value. Set it to 'Otlp' or 'None', or leave it unset to keep the 'Telemetry:Provider' selection.");
            }

            if (exporter == TelemetryExporter.Otlp && !IsUsableEndpoint(configuration[OtlpEndpointSettingName]))
            {
                throw new InvalidOperationException(
                    $"'{ExporterEnvironmentVariableName}' is 'Otlp', but the required setting '{OtlpEndpointSettingName}' is missing, empty or not an absolute http or https URI. Set it to the OpenTelemetry Collector endpoint.");
            }

            return exporter;
        }

        private static bool IsUsableEndpoint(string? endpoint)
        {
            return !string.IsNullOrWhiteSpace(endpoint)
                && Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri? uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && !string.IsNullOrEmpty(uri.Host);
        }
    }
}
