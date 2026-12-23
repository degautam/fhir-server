# Verification summary — 003-integrationTest-telemetry-otlp (TC-OTEL)

**Status: success** — 11 of 11 selected tests ran and passed (10 test methods, one per TC-OTEL case; TC-OTEL-006 has 2 theory rows).
There is one recorded spec deviation (D-1) and the re-freeze recommended below. **Every check is mocked.** Wire compatibility with a live
OpenTelemetry Collector is **UNVERIFIED** (validation.md #4).

- Started 2026-12-10T21:04:10+05:30 (coordinator; own first timestamp 21:04:50+05:30). Tests were green at about 21:34+05:30.
- SDK: `C:\Program Files\dotnet\dotnet.exe` 11.0.101. The required `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe` does not exist on
  this machine. `global.json` (11.0.100) was not changed.
- Branch `users/degautam/azure-local-port`. Nothing was committed, staged, stashed or reset. `samples/azure-local/aks/` (untracked) and
  `samples/azure-local/k3d/` were not touched.
- Planning table: [post-migration-plan.md](post-migration-plan.md).

## Baseline integrity (skill Step 1)

The frozen bundle `../test-cases/` (35 files) was consumed unchanged. Its aggregate SHA-256 (sorted `sha256  path` lines) was
`1370081653C8A4C69175586D1FD14B1C116AA7BCC157D7D2DA19C8589CECF7F3` both at task start and at task end. Every file's last-write time is
at or before 20:34:04, which is earlier than 001's finish at 20:36:56. The bundle is linked into the test output unchanged as
`AzureLocal\testdata` (rule R12).

## Files changed (test code only; no production change)

| File | Change |
|---|---|
| `test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj` | Adds one `<None Include=…azure-local-r4-remaining-ports\test-cases\testdata\**\* LinkBase="AzureLocal\testdata">` item (R12). |
| `test/…/AzureLocal/TelemetryOtlpPostMigrationTests.cs` (new) | 10 methods `TcOtel001_…` to `TcOtel010_…`, `[Trait(Category, TelemetryOtlp)]`, `[Trait(OwningTeam, Fhir)]`, in the non-parallel environment collection shared with `SecretsConfiguration`. |
| `test/…/AzureLocal/AzureLocalTestData.cs` (new) | Loads the frozen bundle. Applies overlays in the order `baseFile` → `unset` → `set`. Generates `{{RANDOM:<n>}}` = `BASELINE-SENTINEL-<n>-<32 hex>` in memory and rejects any other placeholder kind. |
| `test/…/AzureLocal/SubstitutedOtlpCollector.cs` (new) | Stands in for the OTLP collector as the primary handler of the production exporters' `IHttpClientFactory` clients (`OtlpTraceExporter`, `OtlpMetricExporter`, `OtlpLogExporter`). It records only names and the payload length. |
| `test/…/AzureLocal/ComposedServiceRecorder.cs` (new) | Records the service collection immediately after `Startup.ConfigureServices`, before any test substitution. It also records when startup throws. Uses an innermost `IStartupConfigureServicesFilter`. |
| `test/…/AzureLocal/TelemetryExporterInspector.cs` (new) | Reads the OTLP exporters and endpoints held by the composed `TracerProvider`/`MeterProvider`/`LoggerProvider` through a read-only graph walk. It materializes the lazy export client through the production factory, which sends no request. |

The existing `SecretsConfiguration` helpers (`R4HostComposer`, `OutboundRequestTripwire`, `ProcessEnvironmentScope`,
`CapturingLoggerProvider`, `IdentityDiscoveryHandler`, `SecretsConfigurationTestBase`) are reused without changes.

## Runtime Execution Evidence

Commands were run from the repository root. `PATH` was prefixed with `%LOCALAPPDATA%\Microsoft\dotnet;C:\Program Files\dotnet`.

| # | Command | Result |
|---|---|---|
| 1 | `dotnet build test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj -c Release -warnaserror -warnnotaserror:NU1903 -p:WarningsNotAsErrors=NU1903` | 0 errors; 14 warnings, all pre-existing NU1903 |
| 2 | `dotnet build Microsoft.Health.Fhir.sln -c Release -warnaserror -warnnotaserror:NU1903 -p:WarningsNotAsErrors=NU1903` | 4 errors, all the pre-existing E2E `VerifyExactSdkVersion` (R4/R4B/R5/Stu3 E2E; 11.0.100 pinned, 11.0.101 installed); 106 warnings, all NU1903 (pre-existing); no other warning code |
| 3 | `dotnet test --project test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj -c Release --no-build -- --filter-trait "Category=TelemetryOtlp" --report-trx --report-trx-filename 003-TelemetryOtlp.trx` | **selected 11, executed 11, passed 11, failed 0, skipped 0** (TRX `TestResults/003-TelemetryOtlp.trx`); the same result on an earlier run without TRX |
| 4 | same project, `-- --filter-trait "Category=SecretsConfiguration" --report-trx --report-trx-filename 003-SecretsConfiguration.trx` | 43/43 passed (Key Vault port regression) |
| 5 | same project, `-- --filter-trait "Category=TelemetryOtlp" --filter-trait "Category=SecretsConfiguration"` | 54/54 passed (both categories in one process, isolation check) |
| 6 | `dotnet test --project src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj -c Release --no-build -- --report-trx …` | 103/103 passed; `--filter-trait "Category=TelemetryOtlp"` 43/43 (task 002 unit tests) |
| 7 | Pre-port discrimination check: the same 11 tests on a throwaway copy of 001's pre-port snapshot (`%TEMP%`; HEAD `2085be6c`, `Categories.TelemetryOtlp` added to the copy only; copy deleted afterwards) | 3 passed (TC-OTEL-001, 002, 005), 8 failed (TC-OTEL-003, 004, 006×2, 007, 008, 009, 010), matching every `baselineObserved` in the frozen expectations (no exception, no OTLP provider, Azure Monitor registered on 008) |

Executed test methods (10) = TC-OTEL cases planned (10). Executed test cases (11) include the 2 theory rows of TC-OTEL-006.

The 188 pre-existing time-zone failures (`001-setupBaseline/preexisting-test-failures.md`) are in Core.UnitTests and
SqlServer.UnitTests. This task did not touch those projects or anything they depend on, so they were not re-run. 002's run showed the same 188
names and 0 new failures.

### Per-TC result and the doubles used at runtime (all `mock`; no `real` or `testcontainer` row exists)

| TC | Result | Observed | Test doubles (mechanism) |
|---|---|---|---|
| TC-OTEL-001 | pass | Application Insights registered; no Azure Monitor and no OTLP registration; no request through any handler; no sentinel in logs | AI ingestion: `ITelemetryChannel` substitute. AI live metrics and IMDS heartbeat switched off through `ApplicationInsightsServiceOptions` (no transport seam). SQL/Blob/Cosmos/identity: `R4HostComposer`. |
| TC-OTEL-002 | pass | Azure Monitor registered, `service.name = Microsoft FHIR Server`; no AI or OTLP registration; tripwire empty | Azure Monitor transport: `AzureMonitorOptions.Transport` substitute. VM resource detector: SDK seam `AzureVmMetaDataRequestor.GetAzureVmMetaDataResponse` (restored after the case). Statsbeat: `APPLICATIONINSIGHTS_STATSBEAT_DISABLED=true` (restored). |
| TC-OTEL-003 | pass | `GET /metadata` → 200. Exporters: traces `…:4318/v1/traces`, metrics `…/v1/metrics`, logs `…/v1/logs`. After disposal the collector received `POST /v1/traces`, `/v1/metrics`, `/v1/logs` (`application/x-protobuf`, 1 each) on `otel-collector.baseline.test:4318` only. No AI/Azure Monitor registration. Endpoint host not in logs. | `SubstitutedOtlpCollector` (`acceptAll`), protocol `http/protobuf` (see I-1). Identity discovery: `IdentityDiscoveryHandler` (D-1). |
| TC-OTEL-004 | pass | `otlp` (lower case) selects OTLP for all three signals with the endpoint | as TC-OTEL-003 (compose only) |
| TC-OTEL-005 | pass | 200, `application/fhir+json`, `CapabilityStatement`, `fhirVersion 4.0.1`; no `TelemetryConfiguration`, `TracerProvider`, `MeterProvider` or `LoggerProvider`; collector received 0 requests | collector substitute, which must stay empty; identity (D-1) |
| TC-OTEL-006 (2 rows) | pass | `InvalidOperationException` naming `OTEL_EXPORTER_OTLP_ENDPOINT`. No sentinel or `Password=` in the exception chain or logs. The recorded collection has no AI, Azure Monitor, OTLP or provider registration. | recorder (`Startup` threw) |
| TC-OTEL-007 | pass | `InvalidOperationException` naming `Telemetry__Exporter`. The value and the collector host appear nowhere in the exception chain or logs. Nothing registered. | recorder |
| TC-OTEL-008 | pass | OTLP selected for all three signals despite leftover `Telemetry__Provider=OpenTelemetry`, `Telemetry__ConnectionString` and `APPLICATIONINSIGHTS_CONNECTION_STRING`. No AI/Azure Monitor registration, `TelemetryClient` or `TelemetryConfiguration`. 0 requests to `ingest.baseline.test`. | collector substitute (default gRPC protocol; see I-1) |
| TC-OTEL-009 | pass | Exactly one `IHostedService` = `Microsoft.Health.Fhir.Web.PrometheusMetricsServer`; bound `PrometheusMetricsConfig.Path = /metrics` (enabled); OTLP selected; no Azure telemetry | host composed, not started |
| TC-OTEL-010 | pass | 3 × `GET /metadata` → 200 `CapabilityStatement` while the collector answers 503. Disposal completed without an exception. The collector received 5 POSTs (`/v1/logs` ×2, `/v1/traces` ×2, `/v1/metrics` ×1), all to `otel-collector.baseline.test:4318`. No AI/Azure Monitor registration; tripwire empty. | collector substitute (`unavailable`); identity (D-1) |

Process-wide tripwire (`HttpHandlerDiagnosticListener`, rule R3): **0 real outbound HTTP requests** and **0 SQL connection opens** in every
case. No request, real or through a substitute, went to a forbidden host or suffix in `outbound-tripwire.hosts.json`. The IMDS probe
variables (`IDENTITY_ENDPOINT`, `MSI_ENDPOINT`, `AZURE_FEDERATED_TOKEN_FILE`) are absent on every local case. The process environment was
restored and verified after every case (R6).

## Deviations, interpretations and issues

- **D-1 (spec deviation; re-freeze recommended).** The frozen spec says TC-OTEL-005 "Tripwire allows no host", and
  `allowedOnAzureLocalPaths.TC-OTEL` lists only the collector. Under the frozen Azure Local base (`EnableAadSmartOnFhirProxy=false`,
  authority `https://keycloak.baseline.test/realms/fhir`), the existing, unchanged `SecurityProvider` resolves the OAuth endpoints for
  every `GET /metadata`. It does this through `OidcDiscoveryService`, so one `GET keycloak.baseline.test/realms/fhir/.well-known/openid-configuration`
  reaches the mocked identity-discovery boundary in TC-OTEL-003, 005 and 010. This is sign-in behavior that predates the port, not
  telemetry, and it never reaches the network (tripwire 0). The tests allow exactly this one request through the identity substitute and nothing
  else (`AssertNoOutboundRequestsExceptIssuerDiscovery`). Proposed amendment: add the configured issuer's discovery document
  (through the substitute) to the TC-OTEL allowed list for EP-2 cases, or note it in TC-OTEL-003/005/010. The bundle was **not** changed.
- **I-1 (interpretation of a precondition).** TC-OTEL-003/004/010 say the OTLP transport is `http/protobuf`. The overlays do not
  set a protocol, and the OTLP SDK defaults to gRPC, so the tests set `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf` after the overlay. The
  environment scope restores it. TC-OTEL-008/009 run the overlay unchanged, and their exporters target the gRPC service paths
  (`…:4318/opentelemetry.proto.collector.trace.v1.TraceService/Export`) on port 4318. **Deployment risk for 012:** a collector on
  4318 needs `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf` (or use 4317 for gRPC).
- **Mock-wiring fixes (not spec changes).**
  - TC-OTEL-001: the first runs showed real requests from the Application Insights SDK at composition to IMDS (`169.254.169.254`) and live metrics (`rt.services.visualstudio.com`).
  - TC-OTEL-002: the first runs showed a real IMDS request from the Azure Monitor VM resource detector.
  - The fixes are listed in the per-TC table. Those SDK side channels are **UNVERIFIED**.
- **Observation-only reflection.** The OTel SDK keeps exporters internal, so `TelemetryExporterInspector` reads them through a read-only
  object-graph walk. It materializes the lazy OTLP export client through the production factory, which sends no I/O. The detectors for
  "registered service whose implementation type full name contains …" read the collection that `Startup.ConfigureServices` produced,
  before any test substitution. The tests assert this by checking that the composer's SQL substitute is absent from the record.

## UNVERIFIED (mocked or not run)

- Wire compatibility with a live OpenTelemetry Collector, for OTLP over http/protobuf and over gRPC, including TLS to the collector, trust of the site
  CA through `SSL_CERT_FILE`, and collector-side acceptance of the payloads.
- Delivery to Application Insights / Azure Monitor (Azure branch, registration only). AI live metrics, the AI IMDS heartbeat, the
  Azure Monitor VM resource detector and statsbeat were switched off or substituted.
- CVE status: the `appmod-dotnet-cve-check` call failed (`fetch failed`). No package was added. NuGet audit reports only the two
  pre-existing NU1903 advisories.

## appmod tool results

| Tool | Result |
|---|---|
| `appmod-run-task` | session `70237e02-1f48-4b29-b0e0-679564ca670e`; plan/progress in `.github/modernize/code-migration/20261210211101/` (version-control steps skipped by user constraint) |
| `appmod-dotnet-build-project` (sln, Release) | failed only on the pre-existing NU1903 restore errors (85/86 projects built) |
| `appmod-dotnet-run-test` (R4.Web.UnitTests) | ran the stale Debug bin: 60/60 (same limitation as 001/002; the Release run above is authoritative) |
| `appmod-dotnet-cve-check` | could not run: `fetch failed` |
| `appmod-consistency-validation` | empty diff (changes are uncommitted and untracked); manual review of the 6 changed files: 0 critical, 0 major. Minor: reflection on SDK internals in the inspector and in the Azure Monitor VM seam (version-sensitive; a failure is loud, not a silent pass) |
| `appmod-completeness-validation` | no KB applies (test-only task). Rulebook validation #5 is covered by the tests (tripwire 0; no Azure registration on local paths). No Azure host name or credential is in the new test code. |
