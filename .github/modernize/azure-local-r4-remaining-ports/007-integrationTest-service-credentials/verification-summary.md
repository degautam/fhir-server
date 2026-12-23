# Verification summary — 007-integrationTest-service-credentials (TC-MI)

**Status: success.** All 11 selected tests ran and passed: 10 TC-MI cases, with TC-MI-004 run as a two-row theory. **Every check is
mocked.** A token exchange with a real Keycloak container, using a projected Kubernetes service-account token, is **UNVERIFIED**
(validation.md #4, mocked by request). It isn't reported as passed.

- Coordinator start 2026-12-11T09:05:43+05:30; own first timestamp 09:06:19+05:30. For the finish time, see `taskSummary` in
  `.metadata/tasks.json` and the plan's Execution Timeline.
- SDK: `C:\Program Files\dotnet\dotnet.exe` 11.0.101 (`dotnet` on PATH). `global.json` (11.0.100) wasn't changed.
- Branch `users/degautam/azure-local-port`. Nothing was committed, staged, stashed, reset or checked out, and no branch was created.
  `samples/azure-local/aks/` (untracked; newest file 2026-12-10 16:15) and `samples/azure-local/k3d/` (no diff) weren't touched.
- appmod session `b09e9597-724e-4e2a-bee4-aca96cf0ede7` (`.github/modernize/code-migration/20261211090712/`).

## Baseline integrity

The frozen bundle `../test-cases/` (35 files) was used unchanged. Its aggregate SHA-256 was
`1370081653C8A4C69175586D1FD14B1C116AA7BCC157D7D2DA19C8589CECF7F3` at task start and at task end, the same value as in 003 and 005.
The newest file is from 2026-12-10T20:34:04. The bundle reaches the test output unchanged as `AzureLocal\testdata` through the
existing link from task 003. No case was deferred by re-freezing, and the bundle wasn't edited.

## Files changed (test code only; no production, package or configuration change)

| File | Change |
|---|---|
| `test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/ServiceCredentialsPostMigrationTests.cs` (new) | 10 methods `TcMi001_…` to `TcMi010_…` (TC-MI-004 is a `[Theory]` with 2 rows). Traits `Category=ServiceCredentials` and `OwningTeam=Fhir`; non-parallel environment collection. |
| `test/…/AzureLocal/SubstitutedTokenEndpoint.cs` (new) | In-process Keycloak token endpoint. Serves `token-endpoint.responses.json` behaviors, records each request (method, URL, media type, header names, decoded form), and answers 599 plus a violation for anything else. |
| `test/…/AzureLocal/MountedFiles.cs` (new) | Per-test temporary token file (`{{TEMP_FILE:sa-token}}`), a never-created path (`{{TEMP_PATH_NOT_CREATED:sa-token-missing}}`) and rotation; the folder is deleted afterwards. |
| `test/…/AzureLocal/CredentialConstructionRecorder.cs` (new) | Rule-R4 construction seam: wraps the production DI registrations of `TokenCredential`/`IAccessTokenProvider` through private service keys and records each instance; also listens on the `Azure-Identity` EventSource for token requests. |
| `test/…/AzureLocal/AzureLocalTestData.cs` (003 file) | `SentinelValues.RegisterKind`/`TryResolve` and `ResolvePlaceholders`. Placeholder kinds that aren't registered still throw, so TC-OTEL/TC-KC are unchanged. |

`Categories.ServiceCredentials` (task 006) and the testdata link (task 003) already existed. `R4HostComposer` wasn't changed: its
`IdentityBoundary` seam from task 005 already routes the production `ServiceIdentityTokenEndpoint` client to a substitute.

## Runtime Execution Evidence

All commands ran from the repository root with `dotnet` on PATH.

| # | Command | Result |
|---|---|---|
| 1 | `dotnet build test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj -c Release -warnaserror -warnnotaserror:NU1903 -p:WarningsNotAsErrors=NU1903` | 0 errors; 14 warnings, all pre-existing NU1903 |
| 2 | `dotnet test --project test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj -c Release --no-build -- --filter-trait "Category=ServiceCredentials" --report-trx --report-trx-filename 007-ServiceCredentials.trx` | **selected 11, executed 11, passed 11, failed 0, skipped 0** (about 15 s; TRX `TestResults/007-ServiceCredentials.trx`). The first run was 10/11; see fix round 1 below. |
| 3 | same project, `-- --filter-trait "Category=ServiceCredentials" --filter-trait "Category=KeycloakAuthentication" --filter-trait "Category=TelemetryOtlp" --filter-trait "Category=SecretsConfiguration" --report-trx --report-trx-filename 007-Integration-all-AzureLocal.trx` | **79/79 passed** (11 + 14 + 11 + 43) in one process; the 003/005 and Key Vault port regressions are green |
| 4 | `dotnet build Microsoft.Health.Fhir.sln -c Release -warnaserror -warnnotaserror:NU1903 -p:WarningsNotAsErrors=NU1903` | 4 errors, all the pre-existing E2E `VerifyExactSdkVersion` (R4/R4B/R5/Stu3 E2E; 11.0.100 pinned, 11.0.101 installed); 106 warnings, all NU1903 |
| 5 | `dotnet test --project src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj -c Release --no-build -- --report-trx --report-trx-filename 007-R4.Web.UnitTests.trx` | 128/128; `-- --filter-trait "Category=ServiceCredentials"` 7/7 |
| 6 | `dotnet test --project src/Microsoft.Health.Fhir.Core.UnitTests/Microsoft.Health.Fhir.Core.UnitTests.csproj -c Release --no-build -- --filter-trait "Category=ServiceCredentials"` | 58/58 (task 006 unit tests) |
| 7 | Discrimination check: throwaway copy without the 006 `AddServiceCredentials(services);` call (deleted afterwards; see post-migration-plan Step 6) | 9 failed (all new-contract cases) and 2 passed (TC-MI-001, TC-MI-005: existing behavior for their configuration). This confirms the tests detect the port. |

Executed test methods (10, 11 with theory rows) = TC-MI cases planned (10). The selected count is nonzero.

This task changed no production code, so the 188 pre-existing time-zone failures (`001-setupBaseline/preexisting-test-failures.md`,
Core/SqlServer) weren't re-run in full. Task 006 showed exactly those 49 Core failures and 0 new ones.

### Per-TC result and the doubles used at runtime (all `mock`; no `real` or `testcontainer` row)

| TC | Result | Observed |
|---|---|---|
| TC-MI-001 | pass | `IAccessTokenProvider` = `AzureAccessTokenProvider` holding `ManagedIdentityCredential`; `TokenCredential` = `DefaultAzureCredential`. The seam recorded exactly 2 Azure credentials (4 descriptors wrapped). No Keycloak registration and no `ServiceIdentityOptions`. 0 `Azure-Identity` token events, 0 outbound requests. |
| TC-MI-002 | pass | Returned the substituted `access_token` exactly. 1 POST to `keycloak.baseline.test/realms/fhir/protocol/openid-connect/token`, `application/x-www-form-urlencoded`, form `grant_type=client_credentials`, `client_id=fhir-server-workload`, `client_assertion_type=urn:ietf:params:oauth:client-assertion-type:jwt-bearer`, `client_assertion` = file content, `scope=https://fhir-downstream.baseline.test`, no `Metadata`/`X-IDENTITY-HEADER`. Constructed: `KeycloakServiceAccountTokenCredential`, `KeycloakServiceAccountAccessTokenProvider`. |
| TC-MI-003 | pass | Both calls returned the token. 2 requests: the 1st assertion is the original content, the 2nd is the rotated content (the file is read again; the 1 s token wasn't reused after 2 s). |
| TC-MI-004 | pass (2 rows) | `System.InvalidOperationException` naming only `IDENTITY_TOKEN_ENDPOINT` (or `IDENTITY_CLIENT_ID`) as missing; no `BASELINE-SENTINEL`, client id, Keycloak host or path in the chain. No host was built, 0 requests, 0 Key Vault calls. |
| TC-MI-005 | pass | 200 `application/fhir+json`, `W/"1"`, seed-equal patient, one data-store read. Only realm discovery and certs were requested, through the substitute. The seam wrapped 3 registrations (Azure defaults kept because there's no `IDENTITY_*`) and constructed **0**. 0 `Azure-Identity` events, 0 IMDS/Entra/Azure requests. |
| TC-MI-006 | pass | `AccessTokenProviderException` "…file named by 'IDENTITY_TOKEN_FILE' does not exist or could not be read…"; 0 token-endpoint requests; no path or `sa-token-missing` in the chain or logs |
| TC-MI-007 | pass | `AccessTokenProviderException` "…returned status 401 (invalid_client) for the client named by 'IDENTITY_CLIENT_ID'. No other credential is tried."; exactly 1 request; assertion not in logs or the chain |
| TC-MI-008 | pass | DI `TokenCredential` is `KeycloakServiceAccountTokenCredential` (not an `Azure.Identity` type). Token equal; `ExpiresOn` within [request time, +5 s] (`expires_in: 1`). 1 request matching the frozen form. |
| TC-MI-009 | pass | MI-USE-02 → `KeycloakServiceAccountAccessTokenProvider`, MI-USE-03 → `KeycloakServiceAccountTokenCredential` (the same instance as the provider's `TokenCredential`), MI-USE-06 `IEmbeddingClient` not registered, MI-USE-07 `ICosmosClientInitializer` not registered. No consumer of the concrete `AzureAccessTokenProvider` (0 residual self-registrations). The native-credential services `DefaultSqlConnectionBuilder`, `AzureConnectionStringClientInitializer` and `AzureConnectionStringClientInitializerV2` don't depend, directly or through registered dependencies, on `TokenCredential`/`IAccessTokenProvider`/`ServiceIdentityOptions`, so Keycloak tokens aren't attached to them. |
| TC-MI-010 | pass | `AccessTokenProviderException` "…returned status 503…"; 1 request (no retry, no fallback), only to `keycloak.baseline.test` |

Tripwires checked in every local case (rules R3–R6):
- Token endpoint: 0 violations. Hosts are only `keycloak.baseline.test`; no forbidden exact host or suffix.
- Process-wide listener: 0 real HTTP requests and 0 SQL opens. SQL builder, Blob initializers, the default identity handler and the
  Key Vault factory: 0 calls.
- 0 `Azure.Identity` credentials and 0 `AzureAccessTokenProvider` constructed through DI. 0 `Azure-Identity` events.
- `IDENTITY_ENDPOINT`, `MSI_ENDPOINT` and `AZURE_FEDERATED_TOKEN_FILE` are absent.
- Logs and the exception chain contain no sentinel, access token, assertion, client id or temporary path.
- The environment was restored and verified after each case. 0 temporary token folders were left over.

## Deferred cases

- **None of the 10 TC-MI cases is deferred**, and all of them executed.
- Following the frozen TC-MI-009 text, inventory items **MI-USE-04 and MI-USE-05** (export/import Blob initializers with managed
  identity → S3 keys) are asserted by **tasks 009 and 013 after task 008**. They currently resolve to `AzureExportDestinationClient` /
  `AzureBlobIntegrationDataStoreClient` (logged only). They're unreachable with managed identity on Azure Local, because no
  `StorageAccountUri` is set and the initializer tripwires show 0 calls.
- **MI-USE-08** (SQL `ActiveDirectoryMSI` → SQL login) belongs to **task 010/011 (TC-SQL)**. It has no `diService`, and TC-MI doesn't
  assert it.

## Deviations, interpretations and issues

- **No spec deviation, no re-freeze.**
- **Fix round 1 (test code): Azure credential types live in Azure.Core.** With Azure.Identity 1.21 / Azure.Core 1.64,
  `Azure.Identity.DefaultAzureCredential` and `ManagedIdentityCredential` are defined in the **Azure.Core** assembly and type-forwarded
  from Azure.Identity. The recorder first identified Azure credentials by assembly name and counted 0 in TC-MI-001. It now matches the
  `Azure.Identity` namespace, or the assembly. The frozen phrase "assembly is not Azure.Identity" (MI-USE-02/03, TC-MI-008) is applied
  with this stricter namespace-aware check, and the exact Keycloak types are asserted as well.
- **Finding for 006's unit tests (not changed here).** `StartupServiceCredentialsTests.IsAzureIdentityType`,
  `ServiceIdentityServiceCollectionExtensionsTests` and two `KeycloakServiceAccount*Tests` assertions check
  `Assembly.GetName().Name == "Azure.Identity"`. Those checks pass even when Azure credentials are present. The tests stay correct
  because they also assert the exact Keycloak types and single registrations, but those particular assertions are vacuous. See
  follow-ups.
- **Discrimination-check side effect.** In the throwaway pre-port copy, the real `ManagedIdentityCredential` probed IMDS and the
  `DefaultAzureCredential` chain tried this machine's developer sign-ins (Azure CLI reached Entra and got AADSTS500011 for the
  synthetic resource). No token was obtained, nothing secret was sent, and the copy was deleted. The Azure Local path and the
  workspace runs made **0** real requests.
- **Interpretation (TC-MI-004 construction count).** Startup fails before the container is built, so the DI seam can't construct
  anything. "No `Azure.Identity` credential constructed" holds because no host exists; the Key Vault seam (0 calls) and the
  `Azure-Identity` listener (0 events) confirm it.
- **Isolation.** The `Azure-Identity` EventSource listener is process-wide. Another collection running in parallel and requesting an
  Azure token could only cause a false failure, never a false pass.

## UNVERIFIED (mocked or not run)

- Token exchange with a **real Keycloak container**: a confidential client with signed-JWT client authentication trusting the
  cluster's service-account issuer, a real projected Kubernetes service-account token, real client scopes and audience mappers
  (validation.md #4, mocked by request).
- Kubernetes token projection and rotation on a real cluster (simulated by overwriting a temporary file).
- TLS to the token endpoint with the site CA through `SSL_CERT_FILE`.
- Real managed-identity token acquisition on Azure (TC-MI-001 checks construction only, as frozen), and Application Insights delivery on
  the Azure twin.
- Native credentials for object storage (S3 keys, task 008/009) and SQL (SQL login, task 010/011).
- CVE status: `appmod-dotnet-cve-check` failed (`fetch failed`). No package was added; NuGet audit reports only the two pre-existing
  NU1903 advisories.

## appmod tool results

| Tool | Result |
|---|---|
| `appmod-run-task` | session `b09e9597-724e-4e2a-bee4-aca96cf0ede7`; plan/progress in `.github/modernize/code-migration/20261211090712/`. Version-control steps were skipped by user constraint. |
| `appmod-dotnet-build-project` (integration csproj, Release) | failed only on the pre-existing NU1903 restore errors, because the tool can't pass `-warnnotaserror:NU1903`. The CLI build (row 1) is authoritative. |
| `appmod-dotnet-run-test` (R4.Web.UnitTests) | ran the Debug bin: 128/128 passed (the tool's JSON counters say 0; its output text shows 128) |
| `appmod-dotnet-cve-check` | couldn't run: `fetch failed` |
| `appmod-consistency-validation` | empty diff (changes are uncommitted/untracked relative to `2085be6c`). Manual review of the 5 files: 0 critical, 0 major. Minor: process-wide EventSource listener (see Isolation); `SubstitutedTokenEndpoint` reads the buffered form content synchronously (test-only). |
| `appmod-completeness-validation` + `appmod-search-file` (`new ManagedIdentityCredential\|DefaultAzureCredential>\|new DefaultAzureCredential` in `src/**/*.cs`) | succeeded. No KB applies. The production hits are exactly the frozen inventory: MI-USE-01 Key Vault (unset on Azure Local, seam 0), MI-USE-02/03 (replaced through DI, TC-MI-009), MI-USE-04/05 (owned by 008, unreachable), plus 006 unit tests. |
