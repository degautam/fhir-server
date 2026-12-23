# Task summary: 003-integrationTest

**Result:** success. All 34 frozen cases pass as mocked integration tests. The focused suite passed 20 consecutive runs (10 with runner telemetry on and 10 with it off).
**Session:** `kv-k8s-secrets-003-20261210`. **Branch:** `modernize/dotnet-20261210062847` (provided by the coordinator; no branch was created or switched).
**Inputs:** the frozen 001 bundle in `test-cases/` (`test-cases.md`, `testdata/`, `infra-decision-table.md`, mode `mock`) was used unchanged. Test data is linked into the test output and not copied or edited.
**Test commit:** `4b13e84557758c2f07c6272a7456cacfe4fe5134`. Only the test project changed; there are no production, configuration, package-version, SDK or frozen-bundle changes.

## What was added (test-only)

`test/Microsoft.Health.Fhir.R4.Tests.Integration/`

| File | Purpose |
|---|---|
| `Microsoft.Health.Fhir.R4.Tests.Integration.csproj` | Adds a project reference to `Microsoft.Health.Fhir.R4.Web` (the production `Program`/`Startup`) and an `NSubstitute` `PackageReference`. NSubstitute is already centrally versioned, so no version changed. Links the frozen `testdata/**/*.json` into the output. |
| `SecretsConfiguration/R4HostComposer.cs` | Builds the host through `Program.CreateWebHostBuilder` with `TestServer`. Only the external boundaries in `infra-decision-table.md` are substituted: the Key Vault credential and client factory (the production `SecretClient` with a fake transport), SQL, Cosmos, Blob, identity discovery, and SQL hosted services. |
| `SecretsConfiguration/LocalSecretsCompositionTests.cs` (8) | Unset and empty endpoint, `__` nesting, mixed case, dictionary expansion, special values, identity variables without an endpoint, restart with a rotated value, and Azure/local isolation. |
| `SecretsConfiguration/SecretsStartupValidationTests.cs` (9) | Missing or whitespace SQL fails startup and names the setting only. Also covers disabled consumers, Cosmos without SQL, and invalid or whitespace endpoints with no fallback or disclosure. |
| `SecretsConfiguration/AzureKeyVaultCompositionTests.cs` (9) | Endpoint configured: provider selection, `--`→`:` mapping, precedence and source order, one credential and one client, and failures from the vault boundary. |
| `SecretsConfiguration/R4HostHttpContractTests.cs` (8) | In-process R4 HTTP contract with the **real** JWT bearer handler and role-based authorization: metadata 200, token in the query string 400, 401 without a token, 401 for a wrong audience, 401 for an expired token, 403 without roles, reader 200, and the Azure-branch 401/200 parity case. |
| `SecretsConfiguration/SecretsTestInfrastructureTests.cs` (9) | Self-checks: the tripwire records real-handler requests and attributes only proven test-runner telemetry to the runner (5 theory rows); payloads are not consumed; non-seekable payloads stay strict; the environment scope restores the process. |
| Helpers | `OutboundRequestTripwire`, `OutboundRequest`, `ProcessEnvironmentScope`, `CapturingLoggerProvider`, `IdentityDiscoveryHandler`, `SubstitutedKeyVault`, `VaultSecret`, `BaselineTestData`, `SecretsConfigurationTestBase`, and `SecretsConfigurationCollection` (not parallelized). |

All classes carry `[Trait(Category, SecretsConfiguration)]`. Total: **43 tests**, made up of 34 frozen cases (TC-R4WEB-001..034, mapped 1:1) and 9 infrastructure self-checks.

## Flake diagnosis: an outbound request seen during TC-R4WEB-027

**Root cause: test infrastructure, not the FHIR host.** The `Microsoft.Testing.Extensions.Telemetry` extension, which `xunit.v3.mtp-v2` 4.0.2 pulls in as 2.5.1, runs inside the test process. It flushes its own usage events through the Application Insights SDK to `POST dc.services.visualstudio.com/v2/track`. The tripwire listens to the process-wide `HttpHandlerDiagnosticListener`, so it saw that flush. When the background flush fell inside a case's assertion window, that case failed. Earlier this was TC-R4WEB-027; in this run it was TC-R4WEB-021.

Evidence (temporary diagnostics were removed before the commit):

1. **Telemetry on (default environment):** 9 of 9 diagnostic runs recorded exactly one `POST dc.services.visualstudio.com/v2/track`. The request was gzip `application/x-json-stream` `StreamContent`, sent from a thread-pool thread with no xUnit test context. It came about 25–30 s after the test host started, and `Microsoft.Testing.Extensions.Telemetry` was loaded. A probe run reproduced the failure once, in `SecretsStartupValidationTests` (TC-R4WEB-021).
2. **Payload:** reading the payload without consuming it showed only the events `dotnet/testingplatform/host/testhostbuilt` and `dotnet/testingplatform/host/consoletesthostexit`. These are Microsoft Testing Platform host-lifecycle events, which the FHIR host cannot emit.
3. **Opt-out** (`TESTINGPLATFORM_TELEMETRY_OPTOUT=1`, `DOTNET_CLI_TELEMETRY_OPTOUT=1`): 10 of 10 runs recorded **0** ingestion requests. The tripwire was still active, because its self-check probe was recorded in all 10 runs. Neither variable is read anywhere in the repository.
4. **The host has no telemetry pipeline:** the cases use `Telemetry:Provider=None`, so `Startup.AddTelemetryProvider` registers no Application Insights or OpenTelemetry pipeline. The tests now assert this (`AssertNoTelemetryExporters`) in every HTTP case and in TC-R4WEB-021.

**Fix (test-only, assertion not weakened):** the tripwire still records every real-handler request. A request is attributed to the test runner only when all of these are true:
- it is a `POST` to `dc.services.visualstudio.com/v2/track`;
- its payload is a non-empty Application Insights batch;
- **every** event name in the batch starts with `dotnet/testingplatform/`.

Such requests are listed separately in `TestPlatformTelemetryRequests`. Everything else stays in `HttpRequests`, which every case asserts is empty. That includes any ingestion request carrying even one other event name, any other host, and any non-seekable or unreadable payload. Self-checks prove each of these exclusions and that reading the payload does not consume it. No telemetry production code was changed, which remains scope.md step 2. Because the host was not the source, nothing needs to be recorded as a known host gap.

## Verification

| Check | Command / tool | Result |
|---|---|---|
| Focused mocked integration, 10 consecutive runs, default environment (runner telemetry on) | `dotnet test --project test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj --configuration Release --no-build -- --filter-trait "Category=SecretsConfiguration" --report-trx` | 10/10 runs: total 43, executed 43, passed 43, failed 0, exit 0. TRX counters were checked, and the selected count is nonzero in every run. |
| Same command, 10 consecutive runs with both opt-out variables set | same | 10/10 runs: 43/43 passed, exit 0. |
| Solution build | `appmod-dotnet-build-project` and `dotnet build Microsoft.Health.Fhir.sln --configuration Release -warnaserror` | 0 warnings. The only errors are 4 **pre-existing** `VerifyExactSdkVersion` guards in the R4/R4B/R5/STU3 E2E projects: `global.json` pins SDK 11.0.100 and the machine has 11.0.101. These were not fixed. All other projects compile. |
| R4 Web unit tests | `dotnet test --project src/Microsoft.Health.Fhir.R4.Web.UnitTests/... --configuration Release --no-build -- --report-trx`; `appmod-dotnet-run-test` (Debug) | 60/60. With `Category=SecretsConfiguration`: 17/17. |
| Affected existing unit tests | same pattern | R4 API 1916/1916; R4B/R5/STU3 Web 43/43 each; Azure 145 passed with 10 pre-existing conditional skips (Blob emulator, ACR) and 0 failed. Nothing was deleted or skipped by this task. |
| Consistency | `appmod-consistency-validation` against `601ea810` | The diff contains only test-project files, so production behavior is unchanged: 0 critical, 0 major. |
| Completeness | `appmod-completeness-validation` | No KB patterns apply, and the Azure path is retained per scope.md. `ManagedIdentityCredential` and `SecretClient` for Key Vault are created only in `KeyVaultSecretClientFactory`, which is reached only after the `KeyVault:Endpoint` gate. |
| Local-branch reachability | Inspected `KeyVaultConfigurationBuilderExtensions.AddAzureKeyVaultIfConfigured` | With the endpoint null or empty, it returns before any credential, client or provider is created. Tests assert 0 factory, credential, client and provider calls, and 0 outbound requests. |
| No secrets / Azure defaults | Diff scan (`Password=`, `AccountKey=`, SAS, `client_secret`, PEM, JWT, `InstrumentationKey=`); status check | None found. Values are synthetic `BASELINE-SENTINEL-*` only. Committed `appsettings*.json` and `src/` are unchanged. |
| CVE | — | Not run: excluded by the task's hard constraints. No dependency or version changed. |

## Mocks used and unverified items

Everything above ran in process against substitutes: the Key Vault transport and credential, SQL, Cosmos, Blob, identity discovery (OIDC/JWKS), and the telemetry exporters (disabled). Configuration composition, binding, validation, and authentication/authorization were real.

The following are **UNVERIFIED** (mocks used; never reported as passed):
- live Azure Key Vault (authentication, wire protocol, secret listing);
- actual Kubernetes Secret delivery through `containerEnvFromSecrets`, and on-site rotation;
- wire and site-CA compatibility;
- an actual restart of a disconnected workload;
- the other dependency ports (telemetry, SQL, Blob, identity), which are later work.

## Residual notes

- The test runner's own telemetry still leaves the test process unless it is opted out. This is a property of the test environment, not of the host. CI can set `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` for fully offline test runs.
- If a future Microsoft Testing Platform version renames its event namespace, its flush would be attributed to the host and fail the cases. That would be a strict, visible failure, not a silent pass. Update `OutboundRequest.TestPlatformEventPrefix` after re-checking the evidence.
