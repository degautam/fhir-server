// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// A real outbound HTTP request recorded by <see cref="OutboundRequestTripwire"/>. Only names are recorded:
    /// no query string, header value or payload value.
    /// </summary>
    /// <param name="Method">The HTTP method.</param>
    /// <param name="Host">The request host.</param>
    /// <param name="Path">The absolute path, without the query string.</param>
    /// <param name="TelemetryEventNames">
    /// The event names of the payload when it is an Application Insights envelope batch; empty for any other or unreadable payload.
    /// </param>
    internal sealed record OutboundRequest(string Method, string Host, string Path, IReadOnlyList<string> TelemetryEventNames)
    {
        /// <summary>
        /// The ingestion host and path used by the Microsoft Testing Platform telemetry extension (the Application Insights default).
        /// </summary>
        public const string TestPlatformTelemetryHost = "dc.services.visualstudio.com";

        public const string TestPlatformTelemetryPath = "/v2/track";

        /// <summary>
        /// The event-name namespace of the Microsoft Testing Platform telemetry extension; no host code emits it.
        /// </summary>
        public const string TestPlatformEventPrefix = "dotnet/testingplatform/";

        /// <summary>Gets the request as "METHOD host/path".</summary>
        public string Request => $"{Method} {Host}{Path}";

        /// <summary>
        /// Gets a value indicating whether the request is positively identified as the test runner's own usage telemetry, not traffic
        /// of the host under test: a POST to the test-platform ingestion endpoint whose payload is a non-empty Application Insights batch
        /// in which every event belongs to the <see cref="TestPlatformEventPrefix"/> namespace. Any other request, including an
        /// ingestion request carrying a single event of any other name, is attributed to the host under test.
        /// </summary>
        public bool IsTestPlatformTelemetry =>
            string.Equals(Method, "POST", StringComparison.Ordinal)
            && string.Equals(Host, TestPlatformTelemetryHost, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path, TestPlatformTelemetryPath, StringComparison.Ordinal)
            && TelemetryEventNames.Count > 0
            && TelemetryEventNames.All(name => name.StartsWith(TestPlatformEventPrefix, StringComparison.Ordinal));

        public override string ToString()
        {
            return TelemetryEventNames.Count == 0 ? Request : $"{Request} [telemetry events: {string.Join(", ", TelemetryEventNames)}]";
        }
    }
}
