# Verification summary — 005-integrationTest-keycloak-oidc (TC-KC)

**Status: success.** 14 of 14 selected tests ran and passed, one test method per TC-KC case. **Every check is mocked.** Sign-in against a
real Keycloak container (with Active Directory federation) is **UNVERIFIED** (validation.md #4, mocked by request). It is not reported
as passed.

- Coordinator start 2026-12-11T08:14:03+05:30; own first timestamp 08:14:39+05:30. Finish: see `taskSummary` in
  `.metadata/tasks.json` and the plan's Execution Timeline.
- Resumed run: the first run aborted after 004 and recorded nothing for 005. It left draft test files that this run reviewed and
  fixed (see [post-migration-plan.md](post-migration-plan.md), "Provenance").
- SDK: `C:\Program Files\dotnet\dotnet.exe` 11.0.101 (`dotnet` on PATH). `global.json` (11.0.100) was not changed.
- Branch `users/degautam/azure-local-port`. Nothing was committed, staged, stashed, reset or checked out, and no branch was created.
  `samples/azure-local/aks/` (untracked; newest file 2026-12-10 16:15) and `samples/azure-local/k3d/` (no diff) were not touched.
- appmod session `8896e47d-e6e9-4e85-9260-4192dfefbf64` (`.github/modernize/code-migration/20261211081604/`).

## Baseline integrity (skill Step 1)

The frozen bundle `../test-cases/` (35 files) was consumed unchanged. Its aggregate SHA-256 was
`1370081653C8A4C69175586D1FD14B1C116AA7BCC157D7D2DA19C8589CECF7F3` at task start and at task end, the same value task 003
recorded. The newest file is from 2026-12-10T20:34:04, before 001 finished. The bundle reaches the test output unchanged as
`AzureLocal\testdata` through the existing link from task 003.

## Files changed (test code only; no production change)

| File | Change |
|---|---|
| `test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/KeycloakAuthenticationPostMigrationTests.cs` (new) | 14 methods `TcKc001_…` to `TcKc014_…`, `[Trait(Category, KeycloakAuthentication)]`, `[Trait(OwningTeam, Fhir)]`, non-parallel environment collection. Diagnostic code from the aborted run removed. TC-KC-013 virtualizes only Polly retry waits (`VirtualRetryWaits`). |
| `test/…/AzureLocal/SubstitutedIdentityProvider.cs` (new) | In-process OIDC issuer: serves `discovery-behaviors.json` per behavior and host and records `METHOD host/path`. Unlisted host or path returns 599 and is recorded as a violation. Mints RS256 tokens from `tokens.claims.json` with in-memory RSA-2048 keys, one per `kid`; a JWKS publishes only its behavior's kid. Keys and tokens stay in memory. Diagnostic code removed. |
| `test/…/AzureLocal/AzureLocalTestData.cs` (003 file) | `ApplyBaseFile` (base file without an overlay); comment updated. |
| `test/…/SecretsConfiguration/R4HostComposer.cs` | `IdentityBoundary` (defaults to the existing `IdentityDiscoveryHandler`, replaceable per test) and `SeedPatientFromPath`. The Key Vault port's behavior is unchanged (43/43). |

`Categories.KeycloakAuthentication` and the testdata link already existed (tasks 004 and 003).

## Runtime Execution Evidence

All commands were run from the repository root with `dotnet` on PATH.

| # | Command | Result |
|---|---|---|
| 1 | `dotnet build test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj -c Release -warnaserror -warnnotaserror:NU1903 -p:WarningsNotAsErrors=NU1903` | 0 errors; 14 warnings, all pre-existing NU1903. Without `-warnnotaserror:NU1903`, restore fails on the same NU1903 advisories, as in 001–004. |
| 2 | `dotnet test --project test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj -c Release --no-build -- --filter-trait "Category=KeycloakAuthentication" --report-trx --report-trx-filename 005-KeycloakAuthentication.trx` | **selected 14, executed 14, passed 14, failed 0, skipped 0** (38 s; TRX `TestResults/005-KeycloakAuthentication.trx`) |
| 3 | same project, `-- --filter-trait "Category=SecretsConfiguration" --report-trx --report-trx-filename 005-SecretsConfiguration.trx` | 43/43 passed (Key Vault port regression) |
| 4 | same project, `-- --filter-trait "Category=TelemetryOtlp" --report-trx --report-trx-filename 005-TelemetryOtlp.trx` | 11/11 passed (task 003 regression) |
| 5 | same project, `-- --filter-trait "Category=KeycloakAuthentication" --filter-trait "Category=TelemetryOtlp" --filter-trait "Category=SecretsConfiguration"` | 68/68 passed (one process, isolation check) |
| 6 | `dotnet build Microsoft.Health.Fhir.sln -c Release -warnaserror -warnnotaserror:NU1903 -p:WarningsNotAsErrors=NU1903` | 4 errors, all the pre-existing E2E `VerifyExactSdkVersion` (R4/R4B/R5/Stu3 E2E; 11.0.100 pinned, 11.0.101 installed); 106 warnings, all NU1903; no other warning code |
| 7 | `dotnet test --project src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj -c Release --no-build` | 121/121; `-- --filter-trait "Category=KeycloakAuthentication"` 18/18 |
| 8 | `dotnet test --project src/Microsoft.Health.Fhir.R4.Core.UnitTests/Microsoft.Health.Fhir.R4.Core.UnitTests.csproj -c Release --no-build -- --filter-trait "Category=KeycloakAuthentication"` | 30/30 (task 004 unit tests) |
| 9 | `dotnet test --project src/Microsoft.Health.Fhir.Api.UnitTests/Microsoft.Health.Fhir.R4.Api.UnitTests.csproj -c Release --no-build` | 1917/1917 |
| 10 | Pre-port discrimination check. The same 14 tests ran on a throwaway copy of 001's pre-port snapshot (`%TEMP%`; HEAD `2085be6c`; the 3 test files, `R4HostComposer.cs`, the csproj link, the bundle and `Categories.KeycloakAuthentication` were added to the copy only). The copy was deleted afterwards. | 13 passed. TC-KC-013 failed with `Actual: 200`, which matches its frozen `baselineObserved` (Entra-pattern fallback) and confirms the test discriminates the 004 change. The 13 existing-behavior cases pass before and after the port. |

Executed test methods (14) = TC-KC cases planned (14). Selected count is nonzero.

The 188 pre-existing time-zone failures (`001-setupBaseline/preexisting-test-failures.md`) are in Core.UnitTests and
SqlServer.UnitTests. This task changed no production code and neither of those projects, so they were not re-run. Task 004 showed the
same failures and 0 new ones.

### Per-TC result and the doubles used at runtime (all `mock`; no `real` or `testcontainer` row exists)

| TC | Result | Observed | Test doubles |
|---|---|---|---|
| TC-KC-001 | pass | 200 `application/fhir+json`, `W/"1"`, seed fields equal, no `WWW-Authenticate`. One read of `Patient/azlocal-patient-001`. Issuer got Entra discovery + Entra JWKS only; no `keycloak.baseline.test`. | issuer substitute `#entra`; AI channel / application-id substitutes |
| TC-KC-002 | pass | 200 as above. Realm discovery ≥1 and certs ≥1. One read. Only `keycloak.baseline.test`. | issuer `#keycloak` |
| TC-KC-003 | pass | 401, one Bearer challenge starting `authorization_uri="https://keycloak.baseline.test/realms/fhir", resource_id="fhir-api", realm="fhir-api"`, frozen unauthorized `OperationOutcome`. 0 data-store calls. Issuer not contacted. | issuer `#keycloak` |
| TC-KC-004 | pass | 401 Keycloak challenge (audience `account` rejected); 0 data-store calls | issuer `#keycloak` |
| TC-KC-005 | pass | 401 (expired 600 s ago); 0 data-store calls | issuer `#keycloak` |
| TC-KC-006 | pass | 401. Issuer and tripwire show 0 requests to `entra.baseline.test`. 0 data-store calls. | issuer `#keycloak` |
| TC-KC-007 | pass | 401 for the forged `globalAdmin` token (kid not in the realm JWKS); 0 data-store calls | issuer `#keycloak` |
| TC-KC-008 | pass | 403 frozen forbidden `OperationOutcome` on Keycloak (`roles: []`) and on the Entra twin. Bodies are equal apart from `id`/`meta`. 0 data-store calls. | issuer `#keycloak`, then `#entra` |
| TC-KC-009 | pass | 200 with `roles` as a single string; one read | issuer `#keycloak` |
| TC-KC-010 | pass | 200. `authorization_endpoint`/`token_endpoint`/`issuer`/`jwks_uri` are the realm URLs from discovery; `introspection_endpoint` `http://localhost/connect/introspect`; required scopes, `S256` and grant types present. No `AadSmartOnFhirProxy`, `/oauth2/v2.0/` or `login.microsoftonline.com`. | issuer `#keycloak` |
| TC-KC-011 | pass | 200. Authorize/token endpoints point to `http://localhost/AadSmartOnFhirProxy/…`; issuer/JWKS come from Entra discovery. 0 requests to `keycloak.baseline.test`. | issuer `#entra` |
| TC-KC-012 | pass | 200, `W/"1"`, Unicode patient `azlocal-patient-002` equal to the seed (`aud: [account, fhir-api]`); one read | issuer `#keycloak` |
| TC-KC-013 | pass | Local: 5xx, FHIR/JSON `OperationOutcome` with an `error` issue. Realm discovery requested (48 requests = 2 discoveries × 4 × 6 production retries). No `/oauth2/v2.0/` or `/discovery/v2.0/keys` in body or headers. Twin (Entra authority, discovery 503): 200 with issuer `<authority>/v2.0` and JWKS `<authority>/discovery/v2.0/keys`, the snapshot fallback. | issuer `#keycloak-unavailable`; twin `#entra` with status 503; Polly waits virtualized (46 waits recorded) |
| TC-KC-014 | pass | 401, no `Location`. Issuer request count and tripwire count unchanged during the request. 0 data-store calls. | issuer `#keycloak` |

Tripwires (rules R3–R5), checked in every case:
- Issuer substitute: 0 violations (no unlisted host or path).
- Local runs: only `keycloak.baseline.test`; no forbidden exact host or suffix from `outbound-tripwire.hosts.json`.
- Azure twins: only `entra.baseline.test`.
- Process-wide `HttpHandlerDiagnosticListener`: **0 real outbound HTTP requests** and **0 SQL connection opens**.
- SQL builder, Blob initializers and the default identity handler: 0 calls. No Key Vault credential or client.
- `IDENTITY_ENDPOINT`, `MSI_ENDPOINT` and `AZURE_FEDERATED_TOKEN_FILE` are absent on local runs.
- No minted token or `BASELINE-SENTINEL` value in logs or bodies.
- The process environment was restored and verified after every case (R6).

## Deviations, interpretations and issues

- **No spec deviation.** No re-freeze is needed for TC-KC.
- **Test fix (TC-KC-013, not a spec change).** The draft timed out: the TestServer client's 100 s limit is shorter than the
  production retry stack on an outage. The default `HttpClient` retries 5 times with 2–32 s waits, and `OidcDiscoveryService`
  wraps that in 3 retries, so one discovery takes about 4.4 min and the request makes two discoveries. The test now virtualizes
  only the waits through Polly's public test seam `Polly.Utilities.SystemClock.SleepAsync`, which is restored on disposal. The
  trigger, the assertions and the retry counts are unchanged.
- **Observation for operations (pre-existing, not introduced by 004).** On a Keycloak outage, any request that needs discovery
  (`/metadata`, `/.well-known/smart-configuration`) waits about 4.4 min per discovery before it answers. Entra had the same
  behavior before falling back. See follow-ups in `summary.json`.
- **Observation from TC-KC-003/014.** An anonymous read and the closed AAD proxy make no discovery request.
- **Isolation note.** `SystemClock.SleepAsync` is process-wide. It is changed only during TC-KC-013, which runs in the non-parallel
  environment collection. A Polly policy in another collection that runs in parallel at that moment would skip its waits; it
  would not fail.

## UNVERIFIED (mocked or not run)

- Sign-in against a real Keycloak container, including the realm with Active Directory federation, real protocol mappers
  (`aud`, `roles`, `oid`, `scope`, `fhirUser`), key rotation and the realm's real discovery/JWKS documents (validation.md #4,
  mocked by request).
- TLS to the realm with the site CA trusted through `SSL_CERT_FILE` (`RequireHttpsMetadata=true` is unchanged; the substitute
  answers in process).
- Entra twin delivery to real Entra ID and Application Insights (registration only, substituted).
- Wall-clock outage latency (waits virtualized in TC-KC-013).
- CVE status: `appmod-dotnet-cve-check` failed (`fetch failed`). No package was added; NuGet audit reports only the two
  pre-existing NU1903 advisories.

## appmod tool results

| Tool | Result |
|---|---|
| `appmod-run-task` | session `8896e47d-e6e9-4e85-9260-4192dfefbf64`; plan/progress/summary in `.github/modernize/code-migration/20261211081604/`. Version-control steps were skipped by user constraint. |
| `appmod-dotnet-build-project` (integration csproj, Release) | failed only on the pre-existing NU1903 restore errors (the tool cannot pass `-warnnotaserror:NU1903`); the CLI build (row 1) is authoritative |
| `appmod-dotnet-run-test` (R4.Web.UnitTests) | ran the Debug bin: 121/121 passed (tool JSON counters report 0 and its output text shows 121) |
| `appmod-dotnet-cve-check` | could not run: `fetch failed` |
| `appmod-consistency-validation` | empty diff (changes are uncommitted/untracked relative to `2085be6c`). Manual review of the 4 files: 0 critical, 0 major. Minor: process-wide Polly clock seam during TC-KC-013 (see isolation note). |
| `appmod-completeness-validation` | no KB applies (test-only task, no old-technology pattern to remove). Rulebook validation #5 is covered by the tripwires (no Entra/Azure host on local paths). |
