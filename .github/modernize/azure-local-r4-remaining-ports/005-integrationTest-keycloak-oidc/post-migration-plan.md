# Post-migration test plan — 005-integrationTest-keycloak-oidc (TC-KC)

Skill: `verify-test-baseline` (guidance, under rulebook precedence). Spec: `../test-cases/test-cases.md` section TC-KC (frozen,
consumed unchanged). Infra decisions: `../test-cases/infra-decision-table.md` (every row `mock`; no `real` or `testcontainer` row).
Test class: `test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/KeycloakAuthenticationPostMigrationTests.cs`
(`[Trait(Category, KeycloakAuthentication)]`, `[Trait(OwningTeam, Fhir)]`, in the non-parallel environment collection shared with
`SecretsConfiguration` and `TelemetryOtlp`, because all three mutate the process environment and read the process-wide tripwire).
One method per TC; the TC-ID is in the method name.

Provenance: the first run aborted after task 004 and left draft versions of `KeycloakAuthenticationPostMigrationTests.cs`,
`SubstitutedIdentityProvider.cs`, the `ApplyBaseFile` addition to `AzureLocalTestData.cs` and the identity-boundary seam in
`R4HostComposer.cs` (written 2026-12-10 22:13–22:35, with temporary `TEMP-DIAG` code and TC-KC-013 failing). This run treated
them as unreviewed drafts: each method was re-checked against its TC-KC case (table below), the diagnostic code was removed and
TC-KC-013 was fixed (see Step 5).

## Step 1 — Baseline integrity

The bundle is untracked, so integrity is checked against its freeze time and a content hash: 35 files, every `LastWriteTime`
≤ 2026-12-10T20:34:04 (001 finished 20:36:56). Aggregate SHA-256 (uppercase file SHA-256, two spaces, backslash path relative to
`test-cases/`, sorted by path, LF-joined) = `1370081653C8A4C69175586D1FD14B1C116AA7BCC157D7D2DA19C8589CECF7F3`, the same value
task 003 recorded, at task start and at task end.

## Step 2 — Infra decision table (loaded as-is)

| Dependency (row) | Decision | Test double used here |
|---|---|---|
| Keycloak realm `fhir` OIDC discovery and JWKS (`keycloak.baseline.test/realms/fhir`) | mock | `SubstitutedIdentityProvider`: serves `discovery-behaviors.json#keycloak` / `#keycloak-unavailable` (discovery document from `openid-configuration.keycloak.json`, JWKS built at runtime from an in-memory RSA-2048 key for `kid azlocal-kc-kid-1`); installed as the primary handler of every `IHttpClientFactory` client and the JWT bearer back channel through `R4HostComposer.IdentityBoundary` |
| Entra ID OIDC discovery and JWKS (synthetic `entra.baseline.test`) | mock | same substitute with `discovery-behaviors.json#entra` (`openid-configuration.entra.json`, runtime JWK for `kid azure-entra-kid-1`); Azure twins only |
| Application Insights ingestion (`ingest.baseline.test`) | mock | Azure twins only: `ITelemetryChannel` and `IApplicationIdProvider` substitutes; live metrics and the Azure instance-metadata module switched off (no transport seam). Delivery UNVERIFIED |
| SQL Server, Blob, Cosmos, Key Vault | mock | `R4HostComposer` substitutions (data store seeded from `seed-data/patient-azlocal-00{1,2}.json`; SQL builder, Blob initializers zero-call tripwires) |
| IMDS / managed identity | mock | never reached (tripwire; probe variables unset by the base files) |

Sanity check: no `real` or `testcontainer` row, so no infra prerequisite can drift.

## Step 3 — Spec readiness

All 14 TC-KC cases have ID, Category, Entry Point Type, Entry Point, Trigger, Preconditions, Expected Response, Resource
Verification, Negative Verification and Data References; every referenced `testdata/` path exists (loaded at runtime; a missing
file fails loudly in `AzureLocalTestData.PathOf`). EP-3, EP-4 and EP-5 are in the inventory. No re-freeze needed.

## Step 4 — TC → test mapping

Config source for every row: the frozen base file (`configuration/azlocal.base.env.json` for local runs,
`configuration/azure.base.env.json` for Azure twins) applied to the process environment (`unset`, then `set`; R6); `{{RANDOM:…}}`
generated in memory. Cleanup path for every row: host disposed, issuer keys disposed, data-store substitute per test, environment
restored and verified (R6). No row touches a `real` or `testcontainer` dependency.

| TC ID | Test method | Declared Entry Point | Trigger Mechanism (concrete) | Fixtures Loaded |
|---|---|---|---|---|
| TC-KC-001 | `TcKc001_GivenTheAzureEntraConfiguration_WhenAnEntraReaderReadsAPatient_ThenThePatientIsReturned` | EP-3 `GET /Patient/{id}` | TestServer `HttpClient` sends `requests.json#read-patient-001` with `Bearer <entra-reader>` | `azure.base.env.json`, `discovery-behaviors.json#entra`, `openid-configuration.entra.json`, `tokens.claims.json#entra-reader`, `requests.json`, `seed-data/patient-azlocal-001.json`, `kc/http-responses.expected.json#patient-001-200`, `outbound-tripwire.hosts.json` |
| TC-KC-002 | `TcKc002_GivenTheKeycloakConfiguration_WhenAKeycloakReaderReadsAPatient_ThenThePatientIsReturnedThroughRealmDiscoveryAndJwks` | EP-3 | same request with `<kc-reader>` | `azlocal.base.env.json`, `discovery-behaviors.json#keycloak`, `openid-configuration.keycloak.json`, `tokens.claims.json#kc-reader`, `requests.json`, `patient-azlocal-001.json`, `http-responses.expected.json#patient-001-200`, `outbound-tripwire.hosts.json` |
| TC-KC-003 | `TcKc003_GivenNoToken_WhenReadingAPatient_ThenTheKeycloakChallengeAndLoginOutcomeAreReturned` | EP-3 | `requests.json#read-patient-001-anonymous` | `azlocal.base.env.json`, `requests.json`, `http-responses.expected.json#unauthorized-401-keycloak` (+ `challengePrefix.keycloak`), `http/operationoutcome.unauthorized.json` |
| TC-KC-004 | `TcKc004_GivenAKeycloakTokenForAnotherAudience_WhenReadingAPatient_ThenTheJwtBearerHandlerRejectsIt` | EP-3 | `read-patient-001` with `<kc-wrong-audience>` | `tokens.claims.json`, `requests.json`, `http-responses.expected.json` |
| TC-KC-005 | `TcKc005_GivenAKeycloakTokenExpiredBeyondTheClockSkew_WhenReadingAPatient_ThenTheJwtBearerHandlerRejectsIt` | EP-3 | `read-patient-001` with `<kc-expired>` (exp = now − 600 s) | `tokens.claims.json`, `http-responses.expected.json` |
| TC-KC-006 | `TcKc006_GivenAnEntraIssuedToken_WhenReadingAPatientOnTheKeycloakHost_ThenItIsRejectedWithoutContactingEntra` | EP-3 | `read-patient-001` with `<entra-reader-on-keycloak-host>` (Entra key, not in the realm JWKS) | `tokens.claims.json`, `http-responses.expected.json`, `outbound-tripwire.hosts.json` |
| TC-KC-007 | `TcKc007_GivenATokenSignedByAnUnpublishedKey_WhenReadingAPatient_ThenTheJwtBearerHandlerRejectsIt` | EP-3 | `read-patient-001` with `<kc-unknown-signing-key>` (`globalAdmin`, unpublished kid) | `tokens.claims.json`, `http-responses.expected.json` |
| TC-KC-008 | `TcKc008_GivenAnAuthenticatedCallerWithoutRoles_WhenReadingAPatient_ThenRoleBasedAuthorizationDeniesItOnKeycloakAndEntra` | EP-3 | local `read-patient-001` with `<kc-no-roles>`; twin on the Azure base with `<entra-no-roles>` | `tokens.claims.json`, `http-responses.expected.json#forbidden-403`, `http/operationoutcome.forbidden.json` |
| TC-KC-009 | `TcKc009_GivenASingleStringRolesClaim_WhenReadingAPatient_ThenThePatientIsReturned` | EP-3 | `read-patient-001` with `<kc-reader-single-role-string>` | `tokens.claims.json`, `patient-azlocal-001.json`, `http-responses.expected.json` |
| TC-KC-010 | `TcKc010_GivenTheAadProxyDisabled_WhenRequestingSmartConfiguration_ThenTheKeycloakRealmEndpointsAreAdvertised` | EP-4 `GET /.well-known/smart-configuration` | `requests.json#smart-configuration` (anonymous) | `azlocal.base.env.json`, `discovery-behaviors.json`, `requests.json`, `kc/smart-configuration.expected.json#keycloak-proxy-disabled` |
| TC-KC-011 | `TcKc011_GivenTheAzureAadProxyEnabled_WhenRequestingSmartConfiguration_ThenTheProxyEndpointsAndEntraIssuerAreAdvertised` | EP-4 | `smart-configuration` on the Azure base | `azure.base.env.json`, `discovery-behaviors.json#entra`, `smart-configuration.expected.json#entra-proxy-enabled` |
| TC-KC-012 | `TcKc012_GivenAMultiAudienceKeycloakToken_WhenReadingAUnicodePatient_ThenThePatientIsReturnedUnchanged` | EP-3 | `requests.json#read-patient-002` with `<kc-reader-multi-audience>` | `tokens.claims.json`, `patient-azlocal-002.json`, `http-responses.expected.json#patient-002-200` |
| TC-KC-013 | `TcKc013_GivenKeycloakDiscoveryIsUnavailable_WhenRequestingSmartConfiguration_ThenAServerErrorIsReturnedWithoutEntraUrls` | EP-4 | `smart-configuration` with `discovery-behaviors.json#keycloak-unavailable`; twin: Entra authority with discovery answering 503 | `discovery-behaviors.json`, `requests.json`, `outbound-tripwire.hosts.json` |
| TC-KC-014 | `TcKc014_GivenTheAadProxyDisabled_WhenCallingTheProxyAuthorizeEndpoint_ThenItAnswers401WithoutAnyRequest` | EP-5 `GET /AadSmartOnFhirProxy/authorize` | `requests.json#aad-proxy-authorize` (anonymous) | `requests.json`, `http-responses.expected.json#aad-proxy-disabled-401` |

Assertions per bullet: Expected Response (status, media type, `ETag`, single Bearer challenge with the frozen prefix, seed-equal
patient fields or the frozen `OperationOutcome` issues, absent headers); Resource Verification (exactly one `IFhirDataStore.GetAsync`
for the seeded key; discovery/JWKS request counts on the substitute); Negative Verification (zero data-store calls, zero requests to
`keycloak.baseline.test` on Azure twins or to `entra.baseline.test`/forbidden hosts and suffixes on local runs, zero real outbound
HTTP and SQL opens through the process-wide tripwire, no Azure credential or vault client, IMDS probe variables absent, no minted
token or sentinel in logs or bodies).

## Step 5 — Trigger audit

| TC ID | Trigger pseudocode | Entry Point Type | Violates forbidden patterns? |
|---|---|---|---|
| TC-KC-001…009, 012 | `client.SendAsync(GET /Patient/{id}, Authorization: Bearer <minted>)` | HTTP | No — HTTP through TestServer into the production JWT bearer handler and role-based authorization |
| TC-KC-010, 011, 013 | `client.SendAsync(GET /.well-known/smart-configuration)` | HTTP | No |
| TC-KC-014 | `client.SendAsync(GET /AadSmartOnFhirProxy/authorize?...)` | HTTP | No |

TC-KC-013 fix: the first run's draft timed out because the production retry stack is slow on an outage. The default
`HttpClient` has a transient-error policy (5 retries, 2–32 s waits, `FhirServerServiceCollectionExtensions`), and
`OidcDiscoveryService` wraps it in its own policy (3 retries, 2–8 s plus jitter). One failed discovery therefore takes about
4.4 minutes, and the request makes two discoveries (capability statement + SMART handler), which is more than the TestServer
client's 100 s timeout. The test now virtualizes only the retry waits through Polly's public test seam
`Polly.Utilities.SystemClock.SleepAsync` (restored on disposal). Retry counts and conditions stay those of production: 48
discovery requests and 46 waits were observed, which is 2 × 4 × 6 and 2 × (4 × 5 + 3). Assertions and trigger are unchanged.
