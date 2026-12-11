# Baseline Summary — 001-setupBaseline (Azure Local ports 2–7, R4 host)

**Task:** freeze the R4 Azure behavior baseline and the mocked test strategy for the six remaining Azure Local ports (telemetry, sign-in, service credentials, object storage, SQL, hosting).
**Result:** success. Frozen bundle: `.github/modernize/azure-local-r4-remaining-ports/test-cases/` (`test-cases.md`, `infra-decision-table.md`, `testdata/`, 33 files).
**Branch:** `users/degautam/azure-local-port` (provided by the coordinator; no branch, commit, stash or reset operation performed; every change is left uncommitted).
**Guidance:** skill `create-test-baseline` (adapted for .NET; its "commit" step is skipped by the user's hard constraint). Rulebook `.github/modernize/rulebook/*` (all six files) takes precedence over skill defaults: mode "Azure and Azure Local", R4 only, real-service checks mocked and UNVERIFIED.
**Timestamps:** coordinator start 2026-12-10T19:53:10+05:30; first own timestamp 19:53:42; snapshot copied 19:54:59; finish recorded in `.metadata/tasks.json` and `plan.md`.

## 1. Snapshot identity (taken before any analysis)

| Item | Value |
|---|---|
| Snapshot location (temporary, outside the repo) | `%TEMP%\fhir-baseline-snapshot-azlocal-001-20261210195459` |
| HEAD | `2085be6c58dcadd47940d5a3d9b7b2596d361536` ("Add k3d validation harness and report for the Azure Local secrets port") |
| Trees | root `1b4640950a1676aa61995047b0a9c7bd6ac6eb71`, `src` `59dc3825b7da60ee3f1f1b2651509f63fa8ada6b`, `test` `510bb8e297da62ca6f59f97452ec4dfc9a6a7a98` |
| Working-tree state | staged: none; unstaged: none; untracked: `.github/modernize/azure-local-r4-remaining-ports/` (planning output) and `samples/azure-local/aks/` (user-protected, not copied, not touched). Ignored in `src`: build-generated `SqlServer/Features/Schema/Model/*.Generated.net11.0.cs` and `Migrations/122.sql` (copied), stale `bin`/`obj` only in `src/Microsoft.Health.Fhir.S3*` (not copied), `bin`/`obj` everywhere (not copied) |
| Copied | `src/**`; root build inputs (`global.json`, `Directory.Build.props/.targets`, `Directory.Packages.props`, `nuget.config`, `stylecop.json`, `CustomAnalysisRules*.ruleset`, `xunit.runner.json`, `CodeCoverage.*`, `.editorconfig`, `.gitattributes`, `testauthenvironment.json`, `Microsoft.Health.Fhir.sln`, `R4.slnf`, `AGENTS.md`); test fixtures `test/Configuration`, `test/Microsoft.Health.Fhir.R4.Tests.Integration`, `test/Microsoft.Health.Fhir.Shared.Tests.Integration`, `test/Microsoft.Health.Fhir.R4.Tests.E2E`, `test/Microsoft.Health.Fhir.Shared.Tests.E2E`, `…E2E.Common`, `…Tests.Smart`; `build/**`; `samples/templates/**`. Added at 20:04 after two snapshot-scope test failures (§5): `tools/**` and `.github/modernize/key-vault-to-on-site-kubernetes-secrets/test-cases/**` |
| Verification | 3,600 tracked files hashed with SHA-256: 0 missing, 0 mismatches against the live tree (= HEAD). Re-checked after all builds/tests: 0 changed. Manifest `snapshot-manifest.sha256`, SHA-256 `6C35DE651E951B9AD79226D7D4C104539D225739A1F41595DE61F8DFD419AADC` |
| Live tree | `git status -- src test samples build` shows only the untracked `samples/azure-local/aks/`; this task changed no file outside the modernization work folder |

## 2. Per-module scoping

| Module | Decision | Reason |
|---|---|---|
| `Microsoft.Health.Fhir.R4.Web` (+ shared `Program.cs`/`Startup.cs`) and its deployment definition | **in scope** (`R4WEB`) | Composes telemetry, JWT bearer, credentials, storage and SQL; owns the hosting definition |
| `Api`, `Shared.Api`, `Core`, `Azure`, `SqlServer`, `CosmosDb*` | covered through R4WEB entry points (DI-resolved services); no own spec | Reached only through the R4 host; mocked at external boundaries |
| R4B / R5 / STU3 hosts | out of scope | `scope.md`: R4 only; shared code must still compile |
| `SchemaManager`, tools, samples, SmartLauncher | out of scope | Standalone tools/samples (`scope.md`); `SchemaManager` MI option recorded in the credential inventory only |

## 3. Entry-point inventory (details in `test-cases.md`)

EP-1 host composition (`Program.CreateWebHostBuilder` + `Startup.ConfigureServices`); EP-2 `GET /metadata`; EP-3 `GET /Patient/{id}`; EP-4 `GET /.well-known/smart-configuration`; EP-5 `GET /AadSmartOnFhirProxy/authorize`; EP-6 `GET /health/check`; EP-7 `IAccessTokenProvider`/`TokenCredential` from DI; EP-8 `IExportDestinationClient`; EP-9 `IIntegrationDataStoreClient`; EP-10 `IArtifactProvider` (anonymization); EP-11 `ISqlConnectionBuilder.GetSqlConnection`; EP-12 deployment files (`Dockerfile`, `samples/templates/**`, new Radius `app.bicep`).

Key frozen facts from the snapshot source:

- **Telemetry** (`Startup.cs:393-408`): `Telemetry:Provider` (`None`/`ApplicationInsights`/`OpenTelemetry`, committed default `ApplicationInsights` with empty key and connection string ⇒ nothing registered). `OpenTelemetry` = `UseAzureMonitor` + `service.name = Microsoft FHIR Server` + SQL pool metrics. No `Telemetry:Exporter` and no OTLP exporter exist. Prometheus: `PrometheusMetrics:enabled` → `PrometheusMetricsServer` (`/metrics`, port 1234).
- **Sign-in** (`Startup.cs:295-313`, `SecurityModule`): JWT bearer, `Authority`/`Audience` from `FhirServer:Security:Authentication`, `RoleClaimType = roles`, `MapInboundClaims = false`, `RequireHttpsMetadata = true`, challenge `Bearer authorization_uri="<authority>", resource_id="<aud>", realm="<aud>"`; global `RequireAuthenticatedUser` filter; `RoleBasedFhirAuthorizationService` with `roles.json` (`globalReader`, `globalExporter`, `globalConverter`, `globalImporter`, `globalWriter`, `globalAdmin`, `smartUser`). `EnableAadSmartOnFhirProxy` defaults to `true` in `appsettings.json`; the proxy is Entra-specific (v2.0 scope rewriting). **`OidcDiscoveryService` falls back to the Entra URL pattern when discovery fails** — frozen as TC-KC-013 (new contract for non-Entra authorities).
- **Credentials:** 10 use sites inventoried in `testdata/expectations/mi/credential-inventory.json` (Key Vault factory, `AzureAccessTokenProvider` MI created in its constructor, `IdentityModule` `DefaultAzureCredential`, export and import initializers, embeddings, Cosmos/ARM, SQL `ActiveDirectoryMSI`, template identities, SchemaManager).
- **Blob:** export initializer chosen by `Export:StorageAccountUri` (MI) vs connection string; import client uses 8 MiB ranged reads, `ETag`/`Length` properties, block upload/commit, leases; anonymization configuration from container `anonymization` with optional `If-Match`, 1 MB limit; resource messages captured in `expectations/s3/storage-contract.expected.json`.
- **SQL:** `SqlServer:ConnectionString` required when `DataStore=SqlServer` (Key Vault port). Probe **P-SQL** (offline console app against `Microsoft.Health.SqlServer` 13.0.5 / `Microsoft.Data.SqlClient` 7.1.2, outside the repo): `DefaultSqlConnectionBuilder.GetSqlConnection()` passes the template string unchanged (Authentication=ActiveDirectoryMSI, Encrypt=True, TrustServerCertificate=False, AccessToken null, state Closed); `SqlServerAuthenticationType` = {ManagedIdentity, ConnectionString}, default ConnectionString (obsolete API).
- **Hosting:** `Dockerfile` runtime stage `USER app`, `EXPOSE 8080`, `ASPNETCORE_URLS=http://+:8080`; ACA probes `/health/check` on 8080; `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` adds For/Proto (host default) plus Host/Prefix (`FhirServerServiceCollectionExtensions`); `StorageInitializedHealthCheck` is Degraded (HTTP 200) for 5 minutes, then Unhealthy (503).

## 4. Existing test inventory and conventions

- Conventions: xUnit v3 on Microsoft.Testing.Platform, NSubstitute, AAA, `Given…_When…_Then…`, `[Trait(Traits.OwningTeam, OwningTeam.Fhir)]` + `[Trait(Traits.Category, Categories.X)]`, shared tests via `.projitems`, central package management. Host-level mocked infrastructure already exists from the Key Vault port (`test/Microsoft.Health.Fhir.R4.Tests.Integration/SecretsConfiguration/*`: `R4HostComposer`, `OutboundRequestTripwire`, `IdentityDiscoveryHandler`, `ProcessEnvironmentScope`, `CapturingLoggerProvider`), with frozen test data linked from the work folder through the csproj. The new bundle follows the same pattern (rule R12).
- Relevant existing tests are listed in `test-cases.md` → "Existing Test Coverage".

## 5. Commands and results (cwd = snapshot root unless noted; all offline)

`dotnet` = `C:\Program Files\dotnet\dotnet.exe` (SDK 11.0.101, roll-forward from the pinned 11.0.100). **Deviation:** the mandated `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe` does not exist on this machine (`Test-Path` = False; no `DOTNET_ROOT`); that directory was still prepended to `PATH` as instructed, followed by `C:\Program Files\dotnet` so the SqlServer BuildTimeCodeGenerator finds `dotnet`. `global.json` not edited. `DOTNET_CLI_TELEMETRY_OPTOUT=1`, `TESTINGPLATFORM_TELEMETRY_OPTOUT=1`.

| # | Command | Result |
|---|---|---|
| 1 | `dotnet build <proj> --configuration Release -warnaserror` for R4.Web.UnitTests, R4.Api.UnitTests, SqlServer.UnitTests, R4.Tests.Integration | **Failed at restore (pre-existing, environmental):** `NU1903` promoted to error by `TreatWarningsAsErrors` (Directory.Build.props): `Microsoft.Bcl.Cryptography` 10.0.2 (GHSA-jhxf-6qff-p2jg) and `Microsoft.AspNetCore.Mvc.NewtonsoftJson` 11.0.0 (GHSA-ffhp-5cmr-mj35), high severity, newly published advisories. Same projects on the live tree are affected (identical inputs). |
| 2 | Same for Core.UnitTests, Azure.UnitTests | Succeeded, 0 warnings, 0 errors |
| 3 | `dotnet build <proj> -c Release -warnaserror -warnnotaserror:NU1903 -p:WarningsNotAsErrors=NU1903` for the four projects of row 1 | **Succeeded, 0 errors**; only warnings are the NU1903 advisories (R4.Web.UnitTests 14, R4.Api.UnitTests 4, SqlServer.UnitTests 4, R4.Tests.Integration 14 — duplicates per project). No compiler warning. |
| 4 | `dotnet build test\Microsoft.Health.Fhir.R4.Tests.E2E\… -c Release` (same switches) | **Failed (pre-existing):** `VerifyExactSdkVersion` guard, csproj line 71: "The .NET SDK version required by global.json is 11.0.100 but that version does not seem to be installed." Not fixed. |
| 5 | `dotnet test --project src\Microsoft.Health.Fhir.R4.Web.UnitTests\… -c Release --no-build -- --report-trx` | **60/60 passed** |
| 6 | `… src\Microsoft.Health.Fhir.Azure.UnitTests\…` | **145 passed, 10 skipped** (ACR/pipeline-identity cases skip without `SYSTEM_ACCESSTOKEN` etc.), 0 failed — 155 total |
| 7 | `… src\Microsoft.Health.Fhir.Api.UnitTests\Microsoft.Health.Fhir.R4.Api.UnitTests.csproj` | **1916/1916 passed** |
| 8 | `… src\Microsoft.Health.Fhir.Core.UnitTests\…` | 1729 passed, **50 failed**: 49 pre-existing time-zone failures (see `preexisting-test-failures.md`) + 1 snapshot-scope failure (`FhirPathSeamTests` needs `tools/`) |
| 9 | `… src\Microsoft.Health.Fhir.SqlServer.UnitTests\…` | 1519 passed, **139 failed**, all pre-existing time-zone failures (UTC+05:30, `DateTime`→`DateTimeOffset` out of range) |
| 10 | `… test\Microsoft.Health.Fhir.R4.Tests.Integration\… -- --filter-trait "Category=SecretsConfiguration"` | First run 9 passed, 34 failed: snapshot-scope only (`FileNotFoundException` for the Key Vault port's linked testdata) |
| 11 | Snapshot widened (`tools/**`, Key Vault `test-cases/**`; +242 files, 0 hash mismatches); rebuilt R4.Tests.Integration (0 errors) | — |
| 12 | Rerun row 10 | **43/43 passed** (selected count 43, non-zero) |
| 13 | `… Core.UnitTests … -- --filter-class Microsoft.Health.Fhir.Core.UnitTests.Features.FhirPath.FhirPathSeamTests` | **1/1 passed** |
| 14 | `appmod-dotnet-build-project` (snapshot R4.Web.UnitTests, Release) | Failed: same NU1903 restore errors as row 1 (the tool cannot pass `WarningsNotAsErrors`) |
| 15 | `appmod-dotnet-run-test` (snapshot R4.Web.UnitTests) | Failed: tool runs `--no-build` in Debug and the Debug test host does not exist (tool limitation, as in the Key Vault port); row 5 is the authoritative result |
| 16 | `appmod-dotnet-cve-check` (8 packages) | Failed: `fetch failed` (no network for the tool). The two advisories above come from NuGet audit during restore. CVE remediation is out of scope (plan: code migration only). |
| 17 | Probe P-SQL: `dotnet run --source C:\.tools\.nuget\packages` in `%TEMP%\azlocal-sqlprobe-001` | Output recorded in §3; no connection opened, no network |
| 18 | Snapshot re-verification after all builds/tests | 3,600 files, 0 changed |

**Totals of runnable existing tests (rows 5–10):** 5,611 executed; 5,378 passed, 10 skipped, 223 failed (188 pre-existing time-zone failures + 35 snapshot-scope failures). After widening the snapshot, the 35 snapshot-scope tests passed (rows 12–13), so the only remaining failures are the 188 pre-existing, time-zone-dependent ones, unrelated to the ports. Integration and E2E suites that need SQL/Cosmos/Azurite were not run (R8) and are not counted.

**Pre-existing failures to carry forward (do not fix in the ports):** (a) NU1903 advisories break `-warnaserror` restore — build with `-warnnotaserror:NU1903 -p:WarningsNotAsErrors=NU1903` and report it; (b) `VerifyExactSdkVersion` in the 4 E2E projects; (c) 188 time-zone unit-test failures listed in `preexisting-test-failures.md`.

## 6. Test case counts

71 cases (TC-OTEL 10, TC-KC 14, TC-MI 10, TC-S3 18, TC-SQL 10, TC-HOST 9): 26 happy-path, 12 boundary, 7 special-input, 26 failure; 27 existing-behavior, 44 new-contract. Existing tests referenced, not duplicated (see spec).

## 7. testdata file list (33 files)

`configuration/`: `azlocal.base.env.json`, `azure.base.env.json`, `otel.overlays.json`, `mi.overlays.json`, `s3.overlays.json`, `sql.overlays.json`, `host.overlays.json` ·
`inputs/http/`: `requests.json`, `otlp-collector.responses.json` ·
`inputs/identity/`: `openid-configuration.keycloak.json`, `openid-configuration.entra.json`, `discovery-behaviors.json` ·
`inputs/tokens/`: `tokens.claims.json` ·
`inputs/credentials/`: `token-endpoint.responses.json`, `mounted-files.json` ·
`inputs/storage/`: `s3-store.seed.json`, `export-lines.json`, `anonymization-config.json` ·
`expectations/otel/`: `telemetry-selection.expected.json` ·
`expectations/kc/`: `http-responses.expected.json`, `smart-configuration.expected.json` ·
`expectations/http/`: `operationoutcome.unauthorized.json`, `operationoutcome.forbidden.json` ·
`expectations/mi/`: `credential-inventory.json`, `token-request.expected.json`, `failures.expected.json` ·
`expectations/s3/`: `storage-contract.expected.json` ·
`expectations/sql/`: `connection.expected.json` ·
`expectations/host/`: `hosting.expected.json`, `outbound-tripwire.hosts.json` ·
`seed-data/`: `patient-azlocal-001.json`, `patient-azlocal-002.json`, `import/patients.ndjson`.
All values are synthetic (`*.baseline.test` hosts, zero GUIDs, runtime-generated `BASELINE-SENTINEL-…` placeholders); no credential, key or token is stored.

## 8. Infra decision table

Mode **mock** (plan questionnaire + hard constraints); `infra/` missing ⇒ every one of the 16 rows is `mock` / `n/a` / reason `infra-missing`. See `test-cases/infra-decision-table.md`.

## 9. Freeze checks

Scripted: 71 unique IDs; categories/status counted; 34 distinct `testdata/…` references in the spec and every JSON cross-reference resolve (0 missing); all 33 JSON/NDJSON files parse; every `file#name` fragment resolves; source paths and line references re-checked against the snapshot; banned-phrasing scan clean. Field checklist and coverage gate ticked in `test-cases.md`.

## 10. Decisions frozen as new contracts (flagged for the port tasks)

1. `Telemetry__Exporter` unset keeps today's `Telemetry:Provider` behavior (rulebook "Azure defaults unchanged" overrides the skill's "fail when unset"); `Otlp`/`None` case-insensitive; other values fail without echoing the value.
2. Keycloak: configuration-only for JWT/SMART; the Entra-pattern discovery fallback must not apply to non-Entra authorities (TC-KC-013); `EnableAadSmartOnFhirProxy=false` on Azure Local.
3. Service credential: all three `IDENTITY_*` or none; RFC 7523 client assertion from the token file, re-read for each new token.
4. Storage: selection by `CONNECTION_STORAGE_ENDPOINT` (connection `storage`), one bucket, container id → key prefix, path-style, ambiguous Azure+S3 configuration fails.
5. SQL: selection by `CONNECTION_SQL_HOST` (connection `sql`), app login `SQL_USERNAME`/`SQL_PASSWORD`, `CONNECTION_SQL_TLS` must be `required`, ambiguous with `SqlServer__ConnectionString` fails; the Key Vault port's `SqlServer__ConnectionString` shape keeps working unchanged.
6. Hosting: one new Radius `app.bicep` outside `samples/templates`, `samples/azure-local/k3d` and `samples/azure-local/aks`; Azure templates byte-identical.

A port that needs a different choice must run the unfreeze → amend → re-validate → re-freeze cycle and record it in the plan folder.
