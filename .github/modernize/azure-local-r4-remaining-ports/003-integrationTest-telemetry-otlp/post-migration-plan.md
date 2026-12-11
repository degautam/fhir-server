# Post-migration test plan — 003-integrationTest-telemetry-otlp (TC-OTEL)

Skill: `verify-test-baseline` (guidance). Spec: `../test-cases/test-cases.md` section TC-OTEL (frozen, consumed unchanged).
Infra decisions: `../test-cases/infra-decision-table.md` (every row `mock`; no `real` or `testcontainer` row).
Test class: `test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/TelemetryOtlpPostMigrationTests.cs`
(`[Trait(Category, TelemetryOtlp)]`, non-parallel collection shared with `SecretsConfiguration` because both mutate the
process environment and read the process-wide tripwire). One method per TC; the TC-ID is in the method name.

## Step 1 — Baseline integrity

The bundle is untracked (not committed), so integrity is checked against its freeze time and a content hash:
35 files, every `LastWriteTime` ≤ 2026-12-10T20:34:04 (001 finished 20:36:56); aggregate SHA-256 of
`sha256  relative-path` lines (sorted) = `1370081653C8A4C69175586D1FD14B1C116AA7BCC157D7D2DA19C8589CECF7F3`, computed at
task start and re-computed at task end (see verification-summary.md).

## Step 2 — Infra decision table (loaded as-is)

| Dependency (row) | Decision | Test double used here |
|---|---|---|
| OpenTelemetry Collector, OTLP http/protobuf (`otel-collector.baseline.test:4318`) | mock | `SubstitutedOtlpCollector`: primary handler of the production exporter's `IHttpClientFactory` clients `OtlpTraceExporter`, `OtlpMetricExporter`, `OtlpLogExporter` (transport seam reported by task 002) |
| Application Insights / Azure Monitor ingestion (`ingest.baseline.test`) | mock | Azure branch only: `ITelemetryChannel` substitute (Application Insights) and `AzureMonitorOptions.Transport` substitute (Azure Monitor). Registration asserted; delivery UNVERIFIED |
| Entra / Keycloak discovery | mock | `IdentityDiscoveryHandler` (existing; primary handler of every other `IHttpClientFactory` client) |
| SQL Server, Blob, Cosmos, Key Vault | mock | `R4HostComposer` substitutions (existing, unchanged) |

## Step 3 — Spec readiness

All ten TC-OTEL cases have ID, Category, Entry Point Type, Entry Point, Trigger, Preconditions, Expected Response,
Resource Verification, Negative Verification and Data References; every referenced `testdata/` path exists.
Interpretation recorded (not a spec change): the TC-OTEL-003/004/010 precondition "OTLP transport ... (http/protobuf)"
is applied by setting `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf` in the process environment after the overlay (the
OTLP SDK default is gRPC; skill `application-insights-to-opentelemetry-otlp` documents this variable for port 4318).
The variable is restored with the rest of the environment (R6).

## Step 4 — TC → test mapping

| TC ID | Test method | Declared Entry Point | Trigger Mechanism (concrete) | Fixtures Loaded | Non-mock deps | Config Source | Cleanup Path |
|---|---|---|---|---|---|---|---|
| TC-OTEL-001 | `TcOtel001_GivenAzureApplicationInsightsSettingsAndNoExporter_WhenComposingTheHost_ThenApplicationInsightsStaysSelected` | EP-1 `Program.CreateWebHostBuilder` → `Startup.ConfigureServices` | `Composer.CreateBuilder(args)…Build()` (production composition, TestServer) | `configuration/otel.overlays.json#azure-appinsights`, `configuration/azure.base.env.json` (baseFile), `expectations/otel/telemetry-selection.expected.json` | none | process environment from the overlay | host disposed; environment restored and verified (R6) |
| TC-OTEL-002 | `TcOtel002_GivenAzureMonitorOpenTelemetrySettingsAndNoExporter_WhenComposingTheHost_ThenAzureMonitorStaysSelectedWithTheServiceName` | EP-1 | same | `otel.overlays.json#azure-monitor-otel`, `azure.base.env.json`, `telemetry-selection.expected.json` | none | overlay | same |
| TC-OTEL-003 | `TcOtel003_GivenOtlpExporterAndCollectorEndpoint_WhenServingMetadataAndDisposing_ThenTelemetryIsExportedOnlyToTheCollector` | EP-1 (+ `GET /metadata`, then dispose) | build + `StartAsync`, TestServer `HttpClient` sends `requests.json#metadata`, `Dispose()` | `otel.overlays.json#local-otlp`, `azlocal.base.env.json`, `inputs/http/otlp-collector.responses.json#acceptAll`, `inputs/http/requests.json#metadata`, `telemetry-selection.expected.json`, `expectations/host/outbound-tripwire.hosts.json` | none | overlay + `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf` (precondition) | host disposed in the test (flush); environment restored |
| TC-OTEL-004 | `TcOtel004_GivenLowercaseOtlpExporterValue_WhenComposingTheHost_ThenOtlpIsSelected` | EP-1 | build | `otel.overlays.json#local-otlp-lowercase`, `azlocal.base.env.json`, `telemetry-selection.expected.json` | none | overlay + protocol (as TC-OTEL-003) | host disposed; environment restored |
| TC-OTEL-005 | `TcOtel005_GivenExporterNone_WhenRequestingMetadata_ThenTheHostServesWithoutAnyTelemetryExporter` | EP-2 `GET /metadata` | build + start, TestServer `HttpClient` sends `requests.json#metadata` | `otel.overlays.json#local-none`, `azlocal.base.env.json`, `requests.json`, `telemetry-selection.expected.json` | none | overlay | same |
| TC-OTEL-006 | `TcOtel006_GivenOtlpWithoutAUsableEndpoint_WhenComposingTheHost_ThenStartupFailsNamingTheEndpointSetting` (theory rows `local-otlp-missing-endpoint`, `local-otlp-blank-endpoint`) | EP-1 | build (expected to throw) | `otel.overlays.json#<row>`, `azlocal.base.env.json`, `telemetry-selection.expected.json#startupFailures` | none | overlay | environment restored |
| TC-OTEL-007 | `TcOtel007_GivenAnUnknownExporterValue_WhenComposingTheHost_ThenStartupFailsWithoutEchoingTheValue` | EP-1 | build (expected to throw) | `otel.overlays.json#invalid-exporter`, `azlocal.base.env.json`, `telemetry-selection.expected.json#startupFailures/messageNameRule` | none | overlay | environment restored |
| TC-OTEL-008 | `TcOtel008_GivenOtlpWithLeftoverAzureTelemetrySettings_WhenComposingTheHost_ThenNoAzureTelemetryIsRegistered` | EP-1 | build | `otel.overlays.json#local-otlp-with-azure-settings`, `azlocal.base.env.json`, `telemetry-selection.expected.json` | none | overlay | host disposed; environment restored |
| TC-OTEL-009 | `TcOtel009_GivenOtlpAndPrometheusMetrics_WhenComposingTheHost_ThenThePrometheusServerIsStillRegistered` | EP-1 (`AddPrometheusMetrics`) | build (not started) | `otel.overlays.json#local-otlp-prometheus`, `azlocal.base.env.json`, `telemetry-selection.expected.json` | none | overlay | host disposed; environment restored |
| TC-OTEL-010 | `TcOtel010_GivenTheCollectorIsUnavailable_WhenServingMetadata_ThenRequestsSucceedAndTelemetryIsNotRedirected` | EP-2 `GET /metadata` ×3 | build + start, 3 × `requests.json#metadata`, `Dispose()` | `otel.overlays.json#local-otlp`, `otlp-collector.responses.json#unavailable`, `requests.json`, `outbound-tripwire.hosts.json` | none | overlay + protocol (as TC-OTEL-003) | host disposed in the test; environment restored |

## Step 5 — Trigger audit

| TC ID | Trigger pseudocode | Entry Point Type | Violates forbidden patterns? |
|---|---|---|---|
| TC-OTEL-001, 002, 004, 008, 009 | `Program.CreateWebHostBuilder(args, factory).UseTestServer()…Build()` | Process startup | No — production composition, only boundaries substituted |
| TC-OTEL-006, 007 | `Assert.Throws<InvalidOperationException>(() => builder.Build())` | Process startup | No |
| TC-OTEL-003 | `host.StartAsync(); client.SendAsync(GET /metadata); host.Dispose()` | Process startup + HTTP | No — HTTP through TestServer; flush through production provider disposal |
| TC-OTEL-005 | `client.SendAsync(GET /metadata)` | HTTP | No |
| TC-OTEL-010 | `3 × client.SendAsync(GET /metadata); host.Dispose()` | HTTP | No |

Observation-only helpers (not triggers): `ComposedServiceRecorder` (service collection right after
`Startup.ConfigureServices`, also when it throws; used for the "registered service whose implementation type full
name contains …" detectors), `TelemetryExporterInspector` (reads the exporters held by the composed
`TracerProvider`/`MeterProvider`/`LoggerProvider`; no selection logic re-implemented), `OutboundRequestTripwire`
(process-wide `HttpHandlerDiagnosticListener`).
