# Post-migration test plan — 007-integrationTest-service-credentials (TC-MI)

Skill: `verify-test-baseline` (guidance, under rulebook precedence). Spec: `../test-cases/test-cases.md` section TC-MI (frozen,
consumed unchanged). Infra decisions: `../test-cases/infra-decision-table.md` (every row `mock`; no `real` or `testcontainer` row).
Test class: `test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/ServiceCredentialsPostMigrationTests.cs`
(`[Trait(Category, ServiceCredentials)]`, `[Trait(OwningTeam, Fhir)]`, in the non-parallel environment collection shared with
`SecretsConfiguration`, `TelemetryOtlp` and `KeycloakAuthentication`, because all of them change the process environment and read the
process-wide tripwire). One method per TC; the TC-ID is in the method name. TC-MI-004 is a theory with the two frozen rows.

## Step 1 — Baseline integrity

The bundle is untracked, so integrity is checked against its freeze time and a content hash: 35 files, every `LastWriteTime`
≤ 2026-12-10T20:34:04 (001 finished 20:36:56). Aggregate SHA-256 (uppercase file SHA-256, two spaces, backslash path relative to
`test-cases/`, sorted by path, LF-joined) = `1370081653C8A4C69175586D1FD14B1C116AA7BCC157D7D2DA19C8589CECF7F3` at task start
(09:06) and at task end (09:25). This is the same value that tasks 003 and 005 recorded. (006 recorded `269BA622…` with a different
aggregation formula, so the two values can't be compared directly.)

## Step 2 — Infra decision table (loaded as-is)

| Dependency (row) | Decision | Test double used here |
|---|---|---|
| Keycloak token endpoint (`https://keycloak.baseline.test/realms/fhir/protocol/openid-connect/token`) | mock | `SubstitutedTokenEndpoint`: serves `token-endpoint.responses.json#success` / `#success-lowercase-type-short-lived` / `#invalid-client` / `#unavailable` (`{{RANDOM:ACCESS_TOKEN_n}}` generated in memory). It is the primary handler of every `IHttpClientFactory` client through `R4HostComposer.IdentityBoundary`, so the production `ServiceIdentityTokenEndpoint` client (30 s timeout, 256 KiB limit, no retry policy) reaches it. Every request is recorded with method, URL, media type, header names and decoded form. Any other host or path gets 599 and is recorded as a violation. |
| Projected Kubernetes service-account token (`IDENTITY_TOKEN_FILE`) | mock | `MountedFiles`: `{{TEMP_FILE:sa-token}}` is written to a per-test `%TEMP%\fhir-azlocal-mi-<guid>\sa-token` with `{{RANDOM:SA_TOKEN}}`. Rotation overwrites it with `{{RANDOM:SA_TOKEN_ROTATED}}`. `{{TEMP_PATH_NOT_CREATED:sa-token-missing}}` is never created. The folder is deleted after each test (0 leftovers checked). |
| Keycloak realm discovery + JWKS (TC-MI-005 only) | mock | `SubstitutedIdentityProvider` from task 005 (`discovery-behaviors.json#keycloak`, runtime RSA key, `tokens.claims.json#kc-reader`) |
| IMDS `169.254.169.254` / Entra / Azure hosts | mock (tripwire) | Never reached. The process-wide `HttpHandlerDiagnosticListener` tripwire saw 0 real requests. The forbidden list (exact hosts and suffixes) comes from `outbound-tripwire.hosts.json`, and the probe variables `IDENTITY_ENDPOINT`, `MSI_ENDPOINT` and `AZURE_FEDERATED_TOKEN_FILE` are absent. |
| `Azure.Identity` credential construction | seam (rule R4) | `CredentialConstructionRecorder`: it moves each DI registration of `TokenCredential`, `IAccessTokenProvider` and their subtypes to a private service key, unchanged, and registers a recording factory in its place. The container still chooses the constructor and lifetime. It also listens on the `Azure-Identity` EventSource for token requests (`GetToken*`). |
| Application Insights ingestion (Azure twin TC-MI-001) | mock | Channel and application-id substitutes; live metrics and the Azure instance-metadata module are switched off, as in task 005. Delivery is UNVERIFIED. |
| SQL Server, Blob, Cosmos, Key Vault | mock | `R4HostComposer` substitutions. The SQL builder and the Blob initializers are zero-call tripwires. The Key Vault factory seam has 0 credentials and 0 clients. Cosmos isn't registered on Azure Local. |

Sanity check: there's no `real` or `testcontainer` row, so no infrastructure prerequisite can drift.

## Step 3 — Spec readiness

All 10 TC-MI cases have every required field, and every referenced `testdata/` path exists (loaded at runtime; a missing file fails
loudly in `AzureLocalTestData.PathOf`). EP-1, EP-3 and EP-7 are in the inventory. No re-freeze is needed. `AzureLocalTestData` now
resolves `{{TEMP_FILE:…}}` and `{{TEMP_PATH_NOT_CREATED:…}}` (rule R12) only when a test registers them. Unregistered kinds still
throw, so TC-OTEL and TC-KC behave as before.

## Step 4 — TC → test mapping

Config source for every row: `configuration/mi.overlays.json#<overlay>` applied over its `baseFile` to the process environment
(`unset`, then `set`; R6). Cleanup for every row: the host is disposed, the temporary token folder is deleted, the EventSource
listener is disposed, and the environment is restored and verified (R6).

| TC ID | Test method | Entry Point | Trigger (concrete) | Fixtures |
|---|---|---|---|---|
| TC-MI-001 | `TcMi001_GivenTheAzureConfiguration_WhenResolvingServiceCredentials_ThenTheManagedIdentityRegistrationsAreUnchanged` | EP-1 | `#azure-default`; `Build()`; resolve `IAccessTokenProvider` and `TokenCredential` from a scope | `azure.base.env.json`, `credential-inventory.json` |
| TC-MI-002 | `TcMi002_GivenTheAzureLocalIdentity_WhenGettingAnAccessTokenForAResource_ThenTheServiceAccountTokenIsExchangedAtKeycloak` | EP-7 `IAccessTokenProvider.GetAccessTokenForResourceAsync(https://fhir-downstream.baseline.test)` | `#local-identity`, endpoint `#success`, one call | `mounted-files.json#sa-token`, `token-endpoint.responses.json`, `token-request.expected.json`, `outbound-tripwire.hosts.json` |
| TC-MI-003 | `TcMi003_GivenARotatedServiceAccountToken_WhenANewAccessTokenIsNeeded_ThenTheFileIsReadAgain` | EP-7 | `#success-lowercase-type-short-lived` (`expires_in: 1`): call, overwrite with `{{RANDOM:SA_TOKEN_ROTATED}}`, wait 2 s, call | as 002 |
| TC-MI-004 | `TcMi004_GivenPartialIdentitySettings_WhenComposingTheHost_ThenStartupFailsNamingTheMissingSetting(overlay)` | EP-1 | rows `#local-identity-missing-endpoint`, `#local-identity-missing-client-id`; `Build()` throws | `mi.overlays.json`, `failures.expected.json#startupFailures` |
| TC-MI-005 | `TcMi005_GivenAzureLocalWithoutWorkloadIdentity_WhenServingAnAuthenticatedRead_ThenNoAzureCredentialIsConstructed` | EP-1 + EP-3 | `#local-no-identity`; host started on TestServer; `requests.json#read-patient-001` with `<kc-reader>` | `tokens.claims.json`, `discovery-behaviors.json#keycloak`, `patient-azlocal-001.json`, `kc/http-responses.expected.json#patient-001-200` |
| TC-MI-006 | `TcMi006_GivenTheTokenFileIsMissing_WhenGettingAnAccessToken_ThenAcquisitionFailsNamingTheSettingWithoutARequest` | EP-7 | `#local-identity-token-file-absent`; call | `mounted-files.json#sa-token-missing`, `failures.expected.json#acquisitionFailures` |
| TC-MI-007 | `TcMi007_GivenKeycloakRejectsTheClient_WhenGettingAnAccessToken_ThenAcquisitionFailsWithoutFallbackOrDisclosure` | EP-7 | endpoint `#invalid-client`; call | as 006 |
| TC-MI-008 | `TcMi008_GivenTheDiTokenCredential_WhenGettingATokenForADefaultScope_ThenTheKeycloakCredentialAnswersWithItsExpiry` | EP-7 `TokenCredential.GetTokenAsync(["https://fhir-downstream.baseline.test/.default"])` | endpoint `#success-lowercase-type-short-lived` | `token-request.expected.json` |
| TC-MI-009 | `TcMi009_GivenTheAzureLocalIdentity_WhenResolvingEveryInventoriedService_ThenEachResolvesToItsAzureLocalReplacement` | EP-1 | `#local-identity`; resolve each inventory `diService` of the items owned by 006 or disabled (MI-USE-02, 03, 06, 07) | `credential-inventory.json` |
| TC-MI-010 | `TcMi010_GivenTheTokenEndpointIsUnavailable_WhenGettingAnAccessToken_ThenAcquisitionFailsWithoutFallback` | EP-7 | endpoint `#unavailable` (503 text/plain); call | as 006 |

How each part of a case is asserted:
- **Expected Response:** the exact returned token, the `ExpiresOn` window, the exception type from `exceptionTypeAnyOf`, and the
  must/must-not message fragments checked across the whole exception chain. For TC-MI-005, the frozen 200 response (media type,
  `ETag`, seed-equal fields, no `WWW-Authenticate`).
- **Resource Verification:** token-endpoint request count, and each request matched field by field against
  `token-request.expected.json#request`: method, URL, form media type, exact form in any order, optional `scope` (= resource without
  `/.default`) and absent `Metadata`/`X-IDENTITY-HEADER` headers. `client_assertion` equals the current file content. Credential
  construction counts are read at the DI seam.
- **Negative Verification:** 0 token-endpoint violations; all substituted hosts are in the TC-MI allowed list; no forbidden exact host
  or suffix, through the substitute or the process-wide listener; 0 real HTTP and 0 SQL opens; 0 SQL builder / Blob initializer /
  Key Vault factory calls; 0 `Azure.Identity` credentials and 0 `AzureAccessTokenProvider` constructed through DI; 0 `Azure-Identity`
  token events; when `IDENTITY_*` is selected, no `TokenCredential`/`IAccessTokenProvider` registration with an Azure implementation;
  IMDS probe variables absent. Logs and the exception chain contain no sentinel, access token, client assertion (file content), client
  id (`fhir-server-workload`) or temporary path.

## Step 5 — Trigger audit

| TC ID | Trigger pseudocode | Entry Point Type | Violates forbidden patterns? |
|---|---|---|---|
| TC-MI-001, 004, 009 | `Program.CreateWebHostBuilder(...).UseTestServer()...Build()`, then `scope.ServiceProvider.GetService(T)` | Process startup | No. Production composition; the test resolves services only. |
| TC-MI-002, 003, 006, 007, 010 | `host.Services → IAccessTokenProvider.GetAccessTokenForResourceAsync(uri, ct)` | Public method | No. Production provider and credential, and the production `IHttpClientFactory` client; only the transport's primary handler is substituted. |
| TC-MI-008 | `host.Services → TokenCredential.GetTokenAsync(ctx, ct)` | Public method | No |
| TC-MI-005 | `host.StartAsync(); client.SendAsync(GET /Patient/azlocal-patient-001, Bearer <kc-reader>)` | HTTP | No. The production JWT bearer handler and authorization are used. |

The test code doesn't re-implement selection, validation, scope mapping or form building (rule R1). The construction seam wraps the
production registrations and doesn't replace them.

## Step 6 — Discrimination check (pre-port behavior)

A throwaway copy of the working tree (`%TEMP%\fhir-007-discrim`, without `.git`, `bin`, `obj` or `samples`) had one line removed: the
`AddServiceCredentials(services);` call in `Startup.ConfigureServices`, which is the 006 seam. The integration project was built and
`Category=ServiceCredentials` was run, then the copy was deleted.

Result: 9 failed and 2 passed. All new-contract cases failed: TC-MI-002, 003, both 004 rows, 006, 007, 008, 009 and 010.
TC-MI-002/003/006/007/010 hit `ManagedIdentityCredential` (`AuthenticationFailedException`). TC-MI-008 hit the `DefaultAzureCredential`
chain. TC-MI-004 got no startup failure, and TC-MI-009 resolved the Azure types. TC-MI-001 (existing behavior) and TC-MI-005 passed.
TC-MI-005 is existing behavior in this configuration: with no `IDENTITY_*`, the Azure registrations stay, but nothing resolves them.

**Side effect, disclosed:** without the seam, the pre-port Azure credentials ran for real on this machine. `ManagedIdentityCredential`
probed IMDS, and the `DefaultAzureCredential` chain tried the developer's Azure CLI, Visual Studio, Azure PowerShell and azd sign-ins.
Azure CLI reached Entra, which refused the synthetic resource (AADSTS500011). No token was obtained and no secret was sent; the
resource and file contents were synthetic. This happened only in the throwaway copy, and it's the fallback behavior that the 006 port
removes on Azure Local. The check wasn't repeated. Future discrimination runs for credential ports should set
`AZURE_TOKEN_CREDENTIALS` / exclude the developer credentials, or run without a signed-in developer environment.
