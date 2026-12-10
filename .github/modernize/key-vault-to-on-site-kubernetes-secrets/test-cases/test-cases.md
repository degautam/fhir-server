# Test Cases — R4 secrets configuration (Key Vault → on-site Kubernetes Secrets)

> **FROZEN behavioral specification.** This file, `infra-decision-table.md` and `testdata/` form the baseline bundle of task `001-setupBaseline`. Task `003-integrationTest` consumes them **unchanged**. Any change requires an explicit unfreeze → amend → re-validate → re-freeze cycle, recorded in the plan folder. No test code was generated in the baseline phase.
>
> **Scoping rule:** only entry points of the R4 web host (`src/Microsoft.Health.Fhir.R4.Web`, which compiles the shared `src/Microsoft.Health.Fhir.Shared.Web` sources) are covered. R4B/R5/STU3 hosts are out of scope (`rulebook/scope.md`).

## Metadata

| Field | Value |
|-------|-------|
| Project | Microsoft FHIR Server (`microsoft/fhir-server`) |
| Module | `R4WEB`: `Microsoft.Health.Fhir.R4.Web` host (shared `Program.cs`, `Startup.cs`, R4 HTTP surface) |
| Migration Scope | Azure Key Vault configuration secrets → Kubernetes Secrets created on site, delivered as environment variables (Azure Local); Azure Key Vault path retained (Azure) |
| Created At | 2026-12-10 |
| Status | baseline (frozen) |
| Source identity | commit `187e20d70b4cf21bcf1c5612f4581f6e97edc635`, `src` tree `191cba71a692c0ba5525dc228bf43f50bfc4c067`, `test` tree `3cec1e34208bac908326db4a4778d63641320793`; analysed from a read-only snapshot, not the live workspace |
| Testing Conventions | xUnit v3 (`xunit.v3.mtp-v2`) on Microsoft.Testing.Platform; NSubstitute; Arrange-Act-Assert; naming `Given<State>_When<Action>_Then<Outcome>`; class traits `[Trait(Traits.OwningTeam, OwningTeam.Fhir)]` and `[Trait(Traits.Category, ...)]`; central package management; shared tests through `.projitems` |
| Selection trait | Every new case: `[Trait(Traits.Category, "SecretsConfiguration")]` (add the constant `Categories.SecretsConfiguration` = `"SecretsConfiguration"` to `Microsoft.Health.Fhir.Tests.Common`) |
| Target test projects | Unit-level composition: `src/Microsoft.Health.Fhir.R4.Web.UnitTests` (it already has `InternalsVisibleTo` for the R4 web assembly). Mocked integration and HTTP: `test/Microsoft.Health.Fhir.R4.Tests.Integration` (already references `Microsoft.AspNetCore.TestHost`). |

## Baseline Status Semantics

Each case has a `Baseline Status`:

- **existing-behavior**: observed in the frozen snapshot (source reading, offline probes P1–P5 or existing tests). The case must pass against the migrated code, and the Azure-branch cases prove that the Azure path still works (`rulebook/validation.md` #7).
- **new-contract**: required by the plan and the rulebook but **not present** in the frozen snapshot. The baseline-observed behavior is recorded so the difference stays visible. This bundle makes **no claim** that the new local behavior already exists.

## Execution Rules (binding on every case)

| # | Rule |
|---|---|
| R1 | **Real code in scope.** Configuration composition (the `ConfigureAppConfiguration` delegate in `Program.cs`, or the production method that 002 extracts from it), `DictionaryExpansionConfigurationProvider`, configuration binding, `FhirSdkProviderConfiguration.Validate`, `Startup.ConfigureServices`/`Configure`, `AddFhirServer`, `SecurityModule`, the production JWT bearer handler, `RoleBasedFhirAuthorizationService` and the MVC pipeline all run unmodified. Test code must not re-implement the endpoint gate, name mapping or source ordering. |
| R2 | **Mock only external boundaries** (see `infra-decision-table.md`): vault transport and credential, SQL Server, Cosmos DB, Blob Storage, container registry, embedding endpoint, identity discovery (OIDC metadata and JWKS) and telemetry exporters. |
| R3 | **Outbound tripwire.** Every HTTP pipeline, transport and `HttpMessageHandler` the case can reach is a substitute that records `(host, method, path)`. A request to any host not listed in the case's allowed-hosts line fails the case. Local-branch cases allow **no** vault or Azure host. The allowed host for the HTTP cases is `idp.baseline.test` (identity discovery). The Azure-branch cases allow `baseline-kv.vault.azure.net` through the substituted vault transport only. |
| R4 | **Construction tripwires.** Count vault configuration providers (in `IConfigurationRoot.Providers`), vault clients and Azure credentials constructed during the case. Credential and vault-client counts must be observed at a production seam (for example a factory or delegate that 002 introduces). If no such seam exists, report that assertion as **unverified**. Do not count with test-only re-implementations. |
| R5 | **No disclosure.** Capture all log records (test `ILoggerProvider`) and the full exception chain. Neither may contain `BASELINE-SENTINEL` or any full value of a secret-backed setting from the case inputs. Exception: values the case intentionally reads back through `IConfiguration` or options. |
| R6 | **Process environment isolation.** Before Arrange, snapshot the whole process environment. Apply the case's `unset`/`set` lists (base file first, then overlay). After the case, including on failure, restore the snapshot, and assert that the restored environment equals the snapshot (same names, same values). Serialize environment-mutating cases in one non-parallel xUnit collection. |
| R7 | `ASPNETCORE_ENVIRONMENT=Production` unless a case states otherwise, so no user-secrets source is added and errors are rendered as FHIR `OperationOutcome`. |
| R8 | **No real services.** No cloud login, real credential, Kubernetes access, container, emulator, Azurite, database or outbound network. If a case cannot run without one, report it as **unverified**, never passed. |
| R9 | **Restart semantics.** A "restart" is disposing the composed host and composing a new one in the same process, with no `IConfigurationRoot.Reload()` call. Process-level restarts and platform rotation are **unverified** by these tests. |
| R10 | **Substitution, not bypass.** The production development identity provider stays disabled in the HTTP cases. Tokens are minted at runtime from `testdata/inputs/tokens/*.claims.json` with an in-memory RSA key published only through the substituted JWKS response. Key material and tokens are never written to disk or logs. Auth handlers are not substituted. |
| R11 | **Selection count.** Run with `--filter-trait "Category=SecretsConfiguration"`, assert that the selected test count is non-zero, and report it. |
| R12 | **Paths.** Every `testdata/...` path is relative to this folder (`.github/modernize/key-vault-to-on-site-kubernetes-secrets/test-cases/`). Copy the files to the test output, or embed them; never edit them. |

## Existing Test Coverage

These existing tests are referenced, not duplicated. All passed on the frozen snapshot (see `001-setupBaseline/baseline-summary.md`).

| Entry Point / Unit | Existing Test (FQ name) | Categories Covered |
|---|---|---|
| `DictionaryExpansionConfigurationProvider.Load()` (expansion logic, invalid JSON kept) | `Microsoft.Health.Fhir.Api.UnitTests.Features.Binders.DictionaryExpansionConfigurationProviderTests` (all 4 methods; R4 importer `Microsoft.Health.Fhir.R4.Api.UnitTests`) | happy-path, boundary, special-input |
| `FhirSdkProviderConfiguration.Validate` (in-memory sources) | `Microsoft.Health.Fhir.Core.UnitTests.Config.FhirSdkProviderConfigurationTests` (22 cases) | happy-path, failure, special-input |
| `Startup.ConfigureServices` with an in-memory SQL connection string, no database | `Microsoft.Health.Fhir.Shared.Web.UnitTests.StartupTests.GivenProductionSqlRegistrations_WhenResolvingIndexingConsumers_ThenScopesAreValid` | happy-path |
| `Startup` runtime-configuration / telemetry selection | `Microsoft.Health.Fhir.Shared.Web.UnitTests.StartupTests` (remaining methods) | happy-path, boundary |
| Export / integration storage initializer selection | `Microsoft.Health.Fhir.Azure.UnitTests.FhirServerBuilderAzureRegistrationExtensionsTests` (14 cases) | happy-path, boundary |
| HTTP 401/403 contract against a **service-backed** server | `Microsoft.Health.Fhir.Tests.E2E.Rest.BasicAuthTests` (needs SQL/Cosmos and the development IdP; not runnable offline; reference only) | happy-path, failure |

**Gap:** no existing test exercises `Program.cs` composition (endpoint gate, vault source, source order) or env-delivered secrets at host level. The existing `InProcTestFhirServer` E2E fixture re-creates configuration itself, requires SQL/Cosmos and the development IdP, and must **not** be reused unchanged.

## Entry-Point Inventory

| ID | Entry Point | Type | Source (file:symbol) | Covered by |
|---|---|---|---|---|
| EP-1 | `Microsoft.Health.Fhir.Web.Program.Main(string[])`: configuration composition (`IWebHostBuilder.ConfigureAppConfiguration` delegate: dictionary expansion → `KeyVault:Endpoint` gate → vault source → development-auth source) | Process startup | `src/Microsoft.Health.Fhir.Shared.Web/Program.cs:Program.Main` | existing: `DictionaryExpansionConfigurationProviderTests` (partial); new: TC-R4WEB-001–015, 020, 023–025 |
| EP-2 | `Microsoft.Health.Fhir.Web.Startup.ConfigureServices(IServiceCollection)` and host start (`IWebHost.StartAsync`): consumer binding and startup validation | Process startup | `src/Microsoft.Health.Fhir.Shared.Web/Startup.cs:Startup.ConfigureServices`; `src/Microsoft.Health.Fhir.Shared.Api/Registration/FhirServerServiceCollectionExtensions.cs:AddFhirServer` | existing: `StartupTests`, `FhirSdkProviderConfigurationTests`; new: TC-R4WEB-016–019, 021, 022, 034 |
| EP-3 | `GET /metadata` → `FhirController.Metadata()` | HTTP | `src/Microsoft.Health.Fhir.Shared.Api/Controllers/FhirController.cs:Metadata` | TC-R4WEB-026, 027 |
| EP-4 | `GET /Patient/{id}` → `FhirController.Read(string typeParameter, string idParameter)` | HTTP | `src/Microsoft.Health.Fhir.Shared.Api/Controllers/FhirController.cs:Read` | reference: `BasicAuthTests`; new: TC-R4WEB-028–033 |

**Invocation for EP-1/EP-2:** compose the R4 host through the production code that `Program.Main` uses (the same `WebHost.CreateDefaultBuilder(args)` → `ConfigureAppConfiguration` → `UseStartup<Startup>()` chain, or the production method 002 extracts from it). Pass the case's command line as `args`, replace Kestrel with `Microsoft.AspNetCore.TestHost`, and apply only R2 substitutions. "Composition" means the host is built (configuration and DI container). "Startup" means the host is built and started (`StartAsync`), which runs `Startup.Configure`, startup filters and hosted-service start.

---

## Test Cases

### TC-R4WEB-001 Local secrets from environment — happy path

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-001 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Local (`KeyVault:Endpoint` unset) |
| Baseline Status | existing-behavior |
| Description | With no vault endpoint, secret-backed settings delivered as `Section__Key` environment variables reach `IConfiguration` and bound options, and no vault source, vault client or Azure credential is created. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` to the process environment and compose the host with `args` = `[]`. Resolve `IConfiguration`, `IOptions<ExportJobConfiguration>`, `IOptions<SqlServerDataStoreConfiguration>` and `IFhirRuntimeConfiguration` from the built host.

**Preconditions**

- Committed `appsettings.json` unchanged (`KeyVault:Endpoint` is `null`).
- R2–R6 substitutes and tripwires installed. Allowed hosts: none.

**Expected Response**

Composition returns a host without throwing.

**Resource Verification**

- Configuration and bound-options values equal `testdata/expectations/configuration/local.base.expected.json` (`configuration`, `boundOptions`).
- `IConfigurationRoot.Providers` contains 0 vault configuration providers.

**Negative Verification**

- Vault clients constructed = 0, Azure credentials constructed = 0 (R4).
- Outbound requests = 0 (R3).
- No log record contains `BASELINE-SENTINEL` (R5).

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/expectations/configuration/local.base.expected.json`

---

### TC-R4WEB-002 Empty vault endpoint selects the local branch — boundary

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-002 |
| Category | boundary |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Local (`KeyVault:Endpoint` = empty string) |
| Baseline Status | existing-behavior |
| Description | An endpoint that is present but empty is treated exactly like an unset endpoint. |

**Trigger**

Apply `testdata/configuration/local.base.env.json`. Compose the host with `args` = `["--KeyVault:Endpoint="]` (row `TC-R4WEB-002` of `testdata/configuration/endpoint-gate.cases.json`). Use the command line because an empty environment variable cannot be represented on every OS.

**Preconditions**

- As TC-R4WEB-001.

**Expected Response**

Composition returns a host without throwing. `IConfiguration["KeyVault:Endpoint"]` = `""`.

**Resource Verification**

- All values in `testdata/expectations/configuration/local.base.expected.json` hold.
- 0 vault configuration providers.

**Negative Verification**

- Vault clients = 0, Azure credentials = 0, outbound requests = 0.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/endpoint-gate.cases.json`
- `testdata/expectations/configuration/local.base.expected.json`

---

### TC-R4WEB-003 Environment `__` nesting and key casing — special input

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-003 |
| Category | special-input |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | Four-level `__` names in lower and upper case bind to the canonical, case-insensitive configuration keys and to their options consumers. |

**Trigger**

Apply `testdata/configuration/local.base.env.json`, then the overlay `testdata/configuration/local.mixed-case-nesting.env.json`. Compose with `args` = `[]`.

**Preconditions**

- The canonical-case variable `FhirServer__Operations__Export__StorageAccountConnection` is removed before the lowercase one is set (overlay `unset`).

**Expected Response**

Composition returns a host without throwing.

**Resource Verification**

- Values equal `testdata/expectations/configuration/local.mixed-case-nesting.expected.json` (`configuration`, `boundOptions`).

**Negative Verification**

- Blob clients constructed = 0 (binding must not initialize storage). Vault providers = 0. Outbound requests = 0.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.mixed-case-nesting.env.json`
- `testdata/expectations/configuration/local.mixed-case-nesting.expected.json`

---

### TC-R4WEB-004 Dictionary expansion of environment JSON — special input

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-004 |
| Category | special-input |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | A JSON-dictionary environment value is expanded into child keys and binds to `Dictionary<string,string>` options. A brace-wrapped non-JSON value stays a scalar. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus `testdata/configuration/local.dictionary-expansion.env.json`. Compose with `args` = `[]`.

**Preconditions**

- As TC-R4WEB-001.

**Expected Response**

Composition returns a host without throwing.

**Resource Verification**

- Keys, section children and `IOptions<CoreFeatureConfiguration>.Value.Versioning.ResourceTypeOverrides` (exactly 3 entries) equal `testdata/expectations/configuration/local.dictionary-expansion.expected.json`.
- `BaselineProbe:BraceNotJson` has 0 child keys and value `{not-json}`.

**Negative Verification**

- Vault providers = 0. Outbound requests = 0.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.dictionary-expansion.env.json`
- `testdata/expectations/configuration/local.dictionary-expansion.expected.json`

---

### TC-R4WEB-005 Reserved characters and Unicode preserved — special input

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-005 |
| Category | special-input |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | Secret-backed values containing `;`, `=`, quotes, Unicode and surrounding spaces pass through environment → configuration → options without alteration. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus `testdata/configuration/local.special-values.env.json`. Compose with `args` = `[]`.

**Preconditions**

- As TC-R4WEB-001.

**Expected Response**

Composition returns a host without throwing.

**Resource Verification**

- Each key in `testdata/expectations/configuration/local.special-values.expected.json` has an ordinally equal value (no trim, no Unicode normalization) and 0 child keys.
- `IOptions<SqlServerDataStoreConfiguration>.Value.ConnectionString` is ordinally equal to the expected value.

**Negative Verification**

- Vault providers = 0. Outbound requests = 0. No log record contains `BASELINE-SENTINEL`.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.special-values.env.json`
- `testdata/expectations/configuration/local.special-values.expected.json`

---

### TC-R4WEB-006 Local configuration source order — happy path

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-006 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Local, development-auth source enabled |
| Baseline Status | existing-behavior |
| Description | In Production, the local branch keeps the existing relative order of JSON, environment, command line, dictionary expansion and development-auth sources, with no user-secrets and no vault source. |

**Trigger**

Copy `testdata/configuration/dev-auth-environment.synthetic.json` to the test output. Apply `testdata/configuration/local.base.env.json` plus `testdata/configuration/local.dev-auth.env.json`, with `TestAuthEnvironment__FilePath` set to the copied file's absolute path. Compose with `args` = `[]`.

**Preconditions**

- The development-auth file exists at the configured path.

**Expected Response**

Composition returns a host without throwing.

**Resource Verification**

- The provider kinds in `IConfigurationRoot.Providers` appear in the relative order, with the counts and absences, given in the `local` section of `testdata/expectations/configuration/provider-order.expected.json`.
- `effectiveValues` in that section hold.

**Negative Verification**

- 0 user-secrets sources. 0 vault sources. Outbound requests = 0.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.dev-auth.env.json`
- `testdata/configuration/dev-auth-environment.synthetic.json`
- `testdata/expectations/configuration/provider-order.expected.json`

---

### TC-R4WEB-007 Azure vault secrets mapped and take precedence — happy path

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-007 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Azure (`KeyVault:Endpoint` configured; vault transport and credential substituted) |
| Baseline Status | existing-behavior |
| Description | With the endpoint configured, enabled vault secrets named `Section--Key` become `Section:Key` and override JSON, environment, command-line and dictionary-expanded values for the same key. |

**Trigger**

Apply `testdata/configuration/azure.base.env.json` (environment and `commandLine`). The substituted vault serves `testdata/inputs/vault/vault.v1.secrets.json`, and the substituted credential returns the synthetic token described in `azure.base.env.json`. Compose the host.

**Preconditions**

- Allowed hosts: `baseline-kv.vault.azure.net`, via the substituted vault transport only.

**Expected Response**

Composition returns a host without throwing.

**Resource Verification**

- `configuration`, `absentKeys` and `boundOptions` in `testdata/expectations/configuration/azure.v1.expected.json` hold.
- Vault traffic: exactly 1 logical list operation and 5 secret-get operations, for exactly the names in `vaultTraffic.secretGetNames`. Transport-level challenge round-trips are not counted as operations.

**Negative Verification**

- `CosmosDb--Host` (disabled) is not fetched.
- Requests outside the substituted vault transport = 0.
- No log record contains `BASELINE-SENTINEL`.

**Data References**

- `testdata/configuration/azure.base.env.json`
- `testdata/inputs/vault/vault.v1.secrets.json`
- `testdata/expectations/configuration/azure.v1.expected.json`

---

### TC-R4WEB-008 Azure configuration source order and credential — happy path

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-008 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Azure, development-auth source enabled |
| Baseline Status | existing-behavior |
| Description | Exactly one vault source sits after dictionary expansion and before the development-auth source. It targets the configured vault URI with a system-assigned managed-identity credential and no reload polling. |

**Trigger**

Apply `testdata/configuration/azure.base.env.json`, plus `TestAuthEnvironment__FilePath` from `testdata/configuration/local.dev-auth.env.json` pointing at the copied `testdata/configuration/dev-auth-environment.synthetic.json`. The substituted vault serves `testdata/inputs/vault/vault.dev-auth.secrets.json`. Compose the host.

**Preconditions**

- Allowed hosts: `baseline-kv.vault.azure.net` (substituted transport only).

**Expected Response**

Composition returns a host without throwing.

**Resource Verification**

- The `azure` section of `testdata/expectations/configuration/provider-order.expected.json` holds: relative order, counts, `keyVault.vaultUri`, `keyVault.credentialKind`, `keyVault.reloadInterval` and `effectiveValues`. That includes `FhirServer:Security:Authentication:Audience` = `fhir-api` (the development-auth default wins over the vault-only audience).
- Credential-kind assertion: observed at the production credential seam (R4). Without that seam, report it **unverified**.

**Negative Verification**

- 0 user-secrets sources.
- No vault polling: the total list-operation count is 1 immediately after composition and still 1 after `IConfiguration` is read again from the same host.
- Requests outside the substituted vault transport = 0.

**Data References**

- `testdata/configuration/azure.base.env.json`
- `testdata/configuration/local.dev-auth.env.json`
- `testdata/configuration/dev-auth-environment.synthetic.json`
- `testdata/inputs/vault/vault.dev-auth.secrets.json`
- `testdata/expectations/configuration/provider-order.expected.json`

---

### TC-R4WEB-009 Vault name mapping edges, disabled and empty vault — boundary

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-009 |
| Category | boundary |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Azure |
| Baseline Status | existing-behavior |
| Description | Triple `--` nesting maps to three `:` levels. A single `-` is literal. A disabled secret is skipped, so the lower-precedence value wins. A vault with zero secrets adds no keys. |

**Trigger**

Run A: apply `testdata/configuration/azure.base.env.json`, serve `testdata/inputs/vault/vault.v1.secrets.json`, compose. Run B: same environment, serve `testdata/inputs/vault/vault.empty.secrets.json`, compose a new host.

**Preconditions**

- Allowed hosts: `baseline-kv.vault.azure.net` (substituted transport only).

**Expected Response**

Both compositions return a host without throwing.

**Resource Verification**

- Run A: `Baseline:Nested:Triple:Key` = `kv-triple`, `Baseline-Single-Dash` = `kv-single-dash`, `CosmosDb:Host` = `https://cosmos-env.baseline.test:443/` (the environment value, because the vault secret is disabled), per `testdata/expectations/configuration/azure.v1.expected.json`.
- Run B: the `emptyVault` section of the same file holds (1 list operation, 0 get operations, command-line SQL value effective).

**Negative Verification**

- Run A: `Baseline:Single:Dash` is absent. `CosmosDb--Host` is not fetched.
- Both runs: requests outside the substituted vault transport = 0.

**Data References**

- `testdata/configuration/azure.base.env.json`
- `testdata/inputs/vault/vault.v1.secrets.json`
- `testdata/inputs/vault/vault.empty.secrets.json`
- `testdata/expectations/configuration/azure.v1.expected.json`

---

### TC-R4WEB-010 Vault JSON value is not dictionary-expanded — special input

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-010 |
| Category | special-input |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Azure |
| Baseline Status | existing-behavior |
| Description | Dictionary expansion wraps only environment variables. A JSON-dictionary vault secret stays a scalar, and only the expanded environment entries become child keys. |

**Trigger**

As TC-R4WEB-007 (same inputs).

**Preconditions**

- The environment sets `FhirServer__CoreFeatures__Versioning__ResourceTypeOverrides` to `{ "patient": "versioned-update" }` (in `azure.base.env.json`). The vault holds a different JSON dictionary for the same key (in `vault.v1.secrets.json`).

**Expected Response**

Composition returns a host without throwing.

**Resource Verification**

- `IConfiguration["FhirServer:CoreFeatures:Versioning:ResourceTypeOverrides"]` equals the vault's scalar JSON string.
- The section's children are exactly `["patient"]`.
- Bound `ResourceTypeOverrides` has exactly 1 entry, `patient` → `versioned-update` (per `testdata/expectations/configuration/azure.v1.expected.json`).

**Negative Verification**

- `...:ResourceTypeOverrides:account` and `...:ResourceTypeOverrides:visionprescription` are absent.

**Data References**

- `testdata/configuration/azure.base.env.json`
- `testdata/inputs/vault/vault.v1.secrets.json`
- `testdata/expectations/configuration/azure.v1.expected.json`

---

### TC-R4WEB-011 Vault denies listing — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-011 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Azure |
| Baseline Status | existing-behavior |
| Description | When the vault rejects the list operation with 403, host composition fails, with no fallback to environment values and no local branch. |

**Trigger**

Apply `testdata/configuration/azure.base.env.json`. The substituted vault answers the first list operation as described in `vaultListForbidden` in `testdata/inputs/vault/boundary-failures.json`. Compose the host.

**Preconditions**

- Allowed hosts: `baseline-kv.vault.azure.net` (substituted transport only).

**Expected Response**

Composition throws. The acceptance in `TC-R4WEB-011` of `testdata/expectations/configuration/startup-failures.expected.json` holds.

**Resource Verification**

- Vault traffic: 1 list operation attempted, 0 secret-get operations.

**Negative Verification**

- No host is returned and no request is served.
- The exception chain and logs contain no `BASELINE-SENTINEL` (the environment holds `*-SHADOWED` sentinels).
- Requests outside the substituted vault transport = 0.

**Data References**

- `testdata/configuration/azure.base.env.json`
- `testdata/inputs/vault/boundary-failures.json`
- `testdata/expectations/configuration/startup-failures.expected.json`

---

### TC-R4WEB-012 Credential unavailable — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-012 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Azure |
| Baseline Status | existing-behavior |
| Description | When the managed-identity credential cannot produce a token, composition fails, with no fallback to environment values or another credential. |

**Trigger**

Apply `testdata/configuration/azure.base.env.json`. The credential substitute throws as described in `credentialUnavailable` in `testdata/inputs/vault/boundary-failures.json`. Compose the host.

**Preconditions**

- The credential substitute is injected at the production credential seam (R4). Without that seam the case is **unverified**: it must not be run with a real credential.

**Expected Response**

Composition throws. The acceptance in `TC-R4WEB-012` of `testdata/expectations/configuration/startup-failures.expected.json` holds.

**Resource Verification**

- Vault traffic: 0 successful list operations.

**Negative Verification**

- No second credential type is constructed.
- Requests to any identity endpoint = 0.
- No `BASELINE-SENTINEL` in the exception chain or logs.

**Data References**

- `testdata/configuration/azure.base.env.json`
- `testdata/inputs/vault/boundary-failures.json`
- `testdata/expectations/configuration/startup-failures.expected.json`

---

### TC-R4WEB-013 Legacy provider value delivered by the vault — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-013 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` composition followed by EP-2 `Startup.ConfigureServices` |
| Branch | Azure |
| Baseline Status | existing-behavior |
| Description | A vault secret `FhirServer--CoreFeatures--FhirSdkProvider` (unsupported single value) is applied, and existing startup validation rejects it with the exact message. |

**Trigger**

Apply `testdata/configuration/azure.base.env.json`, serve `testdata/inputs/vault/vault.legacy-fhirsdkprovider.secrets.json`, then build the host (runs `Startup.ConfigureServices`).

**Preconditions**

- Allowed hosts: `baseline-kv.vault.azure.net` (substituted transport only).

**Expected Response**

Host build throws `System.InvalidOperationException` with the exact message in `TC-R4WEB-013` of `testdata/expectations/configuration/startup-failures.expected.json`.

**Resource Verification**

- Vault traffic: 1 list operation, 2 get operations.

**Negative Verification**

- No host is started.
- Requests outside the substituted vault transport = 0.

**Data References**

- `testdata/configuration/azure.base.env.json`
- `testdata/inputs/vault/vault.legacy-fhirsdkprovider.secrets.json`
- `testdata/expectations/configuration/startup-failures.expected.json`

---

### TC-R4WEB-014 Malformed vault endpoint — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-014 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Gate (malformed endpoint) |
| Baseline Status | existing-behavior |
| Description | A non-URI `KeyVault:Endpoint` fails startup clearly, without silently selecting the local branch or making any vault or Azure request. |

**Trigger**

Apply `testdata/configuration/local.base.env.json`, then `KeyVault__Endpoint=not-a-uri` (row `TC-R4WEB-014` of `testdata/configuration/endpoint-gate.cases.json`). Compose with `args` = `[]`.

**Preconditions**

- Allowed hosts: none.

**Expected Response**

Composition throws. The acceptance (`eitherOf`) in `TC-R4WEB-014` of `testdata/expectations/configuration/startup-failures.expected.json` holds. Baseline observed: `System.UriFormatException` "Invalid URI: The format of the URI could not be determined." (probe P1).

**Resource Verification**

- Vault requests = 0 (the vault transport substitute records no request).

**Negative Verification**

- No host is returned (no silent local fallback).
- Outbound requests = 0.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/endpoint-gate.cases.json`
- `testdata/expectations/configuration/startup-failures.expected.json`

---

### TC-R4WEB-015 Whitespace-only vault endpoint — boundary

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-015 |
| Category | boundary |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Gate (whitespace endpoint) |
| Baseline Status | existing-behavior |
| Description | An endpoint of three spaces is malformed, not unset. Startup fails and the local branch is not silently selected. |

**Trigger**

Apply `testdata/configuration/local.base.env.json`. Compose with `args` = `["--KeyVault:Endpoint=   "]` (row `TC-R4WEB-015` of `testdata/configuration/endpoint-gate.cases.json`).

**Preconditions**

- Allowed hosts: none.

**Expected Response**

Composition throws. The acceptance in `TC-R4WEB-015` of `testdata/expectations/configuration/startup-failures.expected.json` holds. Baseline observed: `System.UriFormatException` (probe P2).

**Resource Verification**

- Vault requests = 0.

**Negative Verification**

- No host is returned. Outbound requests = 0.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/endpoint-gate.cases.json`
- `testdata/expectations/configuration/startup-failures.expected.json`

---

### TC-R4WEB-016 Invalid data store selection — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-016 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-2 `Microsoft.Health.Fhir.Web.Startup.ConfigureServices(IServiceCollection)` |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | An unknown `DataStore` value fails host build with the existing message, before any secret consumer initializes. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus variant `invalid-datastore` of `testdata/configuration/local.selection-variants.env.json`. Build the host.

**Preconditions**

- Allowed hosts: none.

**Expected Response**

`System.InvalidOperationException` with exact message `Invalid data store type 'Bogus'.` (per `testdata/expectations/configuration/startup-failures.expected.json`).

**Resource Verification**

- 0 vault configuration providers in the configuration composed before the failure.

**Negative Verification**

- SQL connections opened = 0. Cosmos clients = 0. Outbound requests = 0. No `BASELINE-SENTINEL` in the exception chain.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.selection-variants.env.json`
- `testdata/expectations/configuration/startup-failures.expected.json`

---

### TC-R4WEB-017 Legacy provider value from environment — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-017 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-2 `Microsoft.Health.Fhir.Web.Startup.ConfigureServices(IServiceCollection)` → `AddFhirServer` |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | On the local branch, the environment-delivered legacy single value `FhirServer__CoreFeatures__FhirSdkProvider` is rejected with the same message as the vault-delivered one. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus variant `legacy-fhirsdkprovider` of `testdata/configuration/local.selection-variants.env.json`. Build the host.

**Preconditions**

- Allowed hosts: none.

**Expected Response**

`System.InvalidOperationException` with the exact message in `TC-R4WEB-017` of `testdata/expectations/configuration/startup-failures.expected.json` (matches probe P4).

**Resource Verification**

- 0 vault configuration providers.

**Negative Verification**

- Outbound requests = 0. No `BASELINE-SENTINEL` in the exception chain.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.selection-variants.env.json`
- `testdata/expectations/configuration/startup-failures.expected.json`

---

### TC-R4WEB-018 Missing required SQL secret on the local branch — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-018 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-2 `Microsoft.Health.Fhir.Web.Startup.ConfigureServices(IServiceCollection)` and host start |
| Branch | Local |
| Baseline Status | new-contract |
| Description | With SQL Server selected and `SqlServer:ConnectionString` absent, startup fails deterministically. The error names the setting, never a value, with no vault or Azure fallback. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus `testdata/configuration/local.missing-sql.env.json`. Build and start the host.

**Preconditions**

- SQL boundary substituted (no connection can be opened). Allowed hosts: none.

**Expected Response**

Build or start throws. The acceptance in `TC-R4WEB-018` of `testdata/expectations/configuration/startup-failures.expected.json` holds: a message in the exception chain contains `SqlServer:ConnectionString` or `SqlServer__ConnectionString`.

Baseline observed (probe P3): host start fails with `System.ArgumentNullException` "The SQL connection string cannot be null or white space. (Parameter 'options')". That message does not name the setting, so this case is expected to fail on the baseline code.

**Resource Verification**

- 0 vault configuration providers. Vault clients = 0. Azure credentials = 0.

**Negative Verification**

- The host serves no request.
- No message or log contains `BASELINE-SENTINEL-LOCAL-EXPORT-V1` or `BASELINE-SENTINEL-LOCAL-IMPORT-V1`.
- Outbound requests = 0 (no cloud fallback).

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.missing-sql.env.json`
- `testdata/expectations/configuration/startup-failures.expected.json`

---

### TC-R4WEB-019 Whitespace SQL secret on the local branch — boundary

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-019 |
| Category | boundary |
| Entry Point Type | Process startup |
| Entry Point | EP-2 `Microsoft.Health.Fhir.Web.Startup.ConfigureServices(IServiceCollection)` and host start |
| Branch | Local |
| Baseline Status | new-contract |
| Description | A whitespace-only SQL connection string is treated as missing and fails startup, naming the setting. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus `testdata/configuration/local.whitespace-sql.env.json`. Build and start the host.

**Preconditions**

- As TC-R4WEB-018.

**Expected Response**

Build or start throws. The acceptance in `TC-R4WEB-019` of `testdata/expectations/configuration/startup-failures.expected.json` holds. Baseline: the same `ArgumentNullException` as TC-R4WEB-018.

**Resource Verification**

- 0 vault configuration providers. Azure credentials = 0.

**Negative Verification**

- The host serves no request. Outbound requests = 0. No `BASELINE-SENTINEL` in the exception chain or logs.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.whitespace-sql.env.json`
- `testdata/expectations/configuration/startup-failures.expected.json`

---

### TC-R4WEB-020 Identity variables present but no endpoint — special input

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-020 |
| Category | special-input |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | Managed-identity environment variables (`AZURE_CLIENT_ID`, `IDENTITY_ENDPOINT`, `MSI_ENDPOINT`) do not select the vault branch or cause a credential to be constructed or called. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus `testdata/configuration/local.identity-env-present.env.json`. Compose with `args` = `[]`.

**Preconditions**

- Allowed hosts: none (`identity.baseline.test` is explicitly not allowed).

**Expected Response**

Composition returns a host without throwing.

**Resource Verification**

- The `TC-R4WEB-020` section of `testdata/expectations/configuration/conditional-requirements.expected.json` holds.

**Negative Verification**

- Requests to `identity.baseline.test` = 0. Azure credentials = 0. Vault providers = 0.
- No log contains `BASELINE-SENTINEL-IDENTITY-HEADER`.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.identity-env-present.env.json`
- `testdata/expectations/configuration/conditional-requirements.expected.json`

---

### TC-R4WEB-021 Disabled consumers add no secret requirement — happy path

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-021 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-2 `Microsoft.Health.Fhir.Web.Startup.ConfigureServices(IServiceCollection)` and host start |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | With only SQL enabled and Cosmos, export/import storage, conversion, vector search and telemetry unconfigured or disabled, the host starts. No new secret is required and no disabled consumer initializes an external client. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus `testdata/configuration/local.disabled-consumers.env.json`. Build, start, then stop the host.

**Preconditions**

- SQL boundary substituted so that schema and search-parameter initialization complete. Allowed hosts: none.

**Expected Response**

Build and `StartAsync` complete without throwing. `StopAsync` completes.

**Resource Verification**

- `registrations` in the `TC-R4WEB-021` section of `testdata/expectations/configuration/conditional-requirements.expected.json` hold.

**Negative Verification**

- Every counter in `boundaries` of that section equals 0.
- No startup error names any key in `noErrorNamesAnyOf`.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.disabled-consumers.env.json`
- `testdata/expectations/configuration/conditional-requirements.expected.json`

---

### TC-R4WEB-022 SQL secret not required when Cosmos is selected — boundary

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-022 |
| Category | boundary |
| Entry Point Type | Process startup |
| Entry Point | EP-2 `Microsoft.Health.Fhir.Web.Startup.ConfigureServices(IServiceCollection)` and host start |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | The SQL secret requirement is conditional on `DataStore=SqlServer`. With Cosmos selected and no SQL connection string, no startup validation names the SQL setting. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus `testdata/configuration/local.cosmos-selected-no-sql.env.json`. Build and start the host, with the Cosmos client boundary substituted.

**Preconditions**

- The Cosmos boundary substitute answers database and container initialization in-process. Allowed hosts: none.

**Expected Response**

Build and `StartAsync` complete without throwing. `IFhirRuntimeConfiguration` is `AzureApiForFhirRuntimeConfiguration`.

**Resource Verification**

- The `TC-R4WEB-022` section of `testdata/expectations/configuration/conditional-requirements.expected.json` holds.

**Negative Verification**

- No exception or log names `SqlServer:ConnectionString` or `SqlServer__ConnectionString`.
- Cosmos requests outside the substitute = 0. Vault providers = 0.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.cosmos-selected-no-sql.env.json`
- `testdata/expectations/configuration/conditional-requirements.expected.json`

---

### TC-R4WEB-023 Local rotation needs a restart — happy path

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-023 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition (composed twice) |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | Environment-delivered secrets are read at startup. A changed environment value is not observed by the running host, and is observed after a restart (R9). |

**Trigger**

Run phases 1–3 of `testdata/configuration/local.rotation.env.json` in order. Resolve `IConfiguration` and `IOptions<ExportJobConfiguration>` after each phase.

**Preconditions**

- Allowed hosts: none.

**Expected Response**

Both compositions return a host without throwing.

**Resource Verification**

- The values after each phase equal the `local` section of `testdata/expectations/configuration/rotation.expected.json`.

**Negative Verification**

- After phase 2 the first host still reports the v1 values (no hot reload).
- Vault providers = 0 in both hosts. Outbound requests = 0.

**Data References**

- `testdata/configuration/local.rotation.env.json`
- `testdata/expectations/configuration/rotation.expected.json`

---

### TC-R4WEB-024 Azure rotation needs a restart — happy path

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-024 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition (composed twice) |
| Branch | Azure |
| Baseline Status | existing-behavior |
| Description | Vault secrets are loaded once at startup with no reload polling. A new secret version is observed only after a restart. |

**Trigger**

Apply `testdata/configuration/azure.base.env.json`. The substituted vault serves `testdata/inputs/vault/vault.v1.secrets.json`: compose host 1. Switch the substitute to `testdata/inputs/vault/vault.v2.secrets.json` and read host 1 again. Dispose host 1 and compose host 2.

**Preconditions**

- Allowed hosts: `baseline-kv.vault.azure.net` (substituted transport only).

**Expected Response**

Both compositions return a host without throwing.

**Resource Verification**

- The values and `vaultListOperationsTotal` at each step equal the `azure` section of `testdata/expectations/configuration/rotation.expected.json`.

**Negative Verification**

- Host 1 never reports the v2 value.
- No list operation occurs between composing host 1 and composing host 2.

**Data References**

- `testdata/configuration/azure.base.env.json`
- `testdata/inputs/vault/vault.v1.secrets.json`
- `testdata/inputs/vault/vault.v2.secrets.json`
- `testdata/expectations/configuration/rotation.expected.json`

---

### TC-R4WEB-025 Branch isolation and environment restoration — special input

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-025 |
| Category | special-input |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Microsoft.Health.Fhir.Web.Program.Main(string[])` configuration composition (Azure then local, same process) |
| Branch | Azure then Local |
| Baseline Status | existing-behavior |
| Description | Composing the Azure branch first leaves no state that makes a following local-branch composition create vault or credential objects, and the process environment is restored exactly. |

**Trigger**

1. Snapshot the environment.
2. Compose with `testdata/configuration/azure.base.env.json` and `testdata/inputs/vault/vault.v1.secrets.json`, then dispose the host and restore the environment.
3. Compose with `testdata/configuration/local.base.env.json`.
4. Restore the environment.

**Preconditions**

- Tripwire counters are reset only at step 1.

**Expected Response**

Both compositions return a host without throwing.

**Resource Verification**

- Step 2 host: the values in `testdata/expectations/configuration/azure.v1.expected.json` hold.
- Step 3 host: the values in `testdata/expectations/configuration/local.base.expected.json` hold, and `KeyVault:Endpoint` is null or empty.
- After step 4: the process environment equals the step-1 snapshot (R6).

**Negative Verification**

- During step 3: vault providers = 0, vault clients constructed = 0, Azure credentials constructed = 0, vault requests = 0.

**Data References**

- `testdata/configuration/azure.base.env.json`
- `testdata/configuration/local.base.env.json`
- `testdata/inputs/vault/vault.v1.secrets.json`
- `testdata/expectations/configuration/azure.v1.expected.json`
- `testdata/expectations/configuration/local.base.expected.json`

---

### TC-R4WEB-026 Anonymous capability statement — happy path

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-026 |
| Category | happy-path |
| Entry Point Type | HTTP |
| Entry Point | EP-3 `GET /metadata` (`FhirController.Metadata`) |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | The R4 host started on the local secrets branch, with authentication enabled, serves the anonymous R4 capability statement. |

**Trigger**

Start the in-process R4 host with `testdata/configuration/http-host.local.env.json`. Send request `metadata` from `testdata/inputs/http/requests.json`.

**Preconditions**

- Identity discovery is substituted and serves `testdata/inputs/identity/openid-configuration.json` and the runtime JWKS.
- The SQL/data-store boundary is substituted and reports search parameters initialized.
- Allowed hosts: `idp.baseline.test` (substituted handler only).

**Expected Response**

Status 200, as in `metadata-200` of `testdata/expectations/http/responses.expected.json` (`resourceType` = `CapabilityStatement`, `fhirVersion` = `4.0.1`).

**Resource Verification**

- `none`: the read-only capability request changes no resource.

**Negative Verification**

- Vault providers = 0. Requests to hosts other than `idp.baseline.test` = 0.

**Data References**

- `testdata/configuration/http-host.local.env.json`
- `testdata/inputs/http/requests.json`
- `testdata/inputs/identity/openid-configuration.json`
- `testdata/expectations/http/responses.expected.json`

---

### TC-R4WEB-027 Access token in the URL is rejected — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-027 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-3 `GET /metadata` (`FhirController.Metadata`), rejected by `AccessTokenUrlValidationMiddleware` |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | A JWT passed in the query string is rejected with 400 before routing, and the token is not echoed in the response or logs. |

**Trigger**

As TC-R4WEB-026. Mint `<reader-jwt>` from `testdata/inputs/tokens/reader.claims.json` and send request `metadata-token-in-query` from `testdata/inputs/http/requests.json`.

**Preconditions**

- As TC-R4WEB-026.

**Expected Response**

Status 400 with the exact body text in `token-in-query-400` of `testdata/expectations/http/responses.expected.json`.

**Resource Verification**

- `none`: the request is rejected before any resource access.

**Negative Verification**

- The response body and every captured log record do not contain the minted token string.
- Data-store substitute calls = 0.

**Data References**

- `testdata/configuration/http-host.local.env.json`
- `testdata/inputs/http/requests.json`
- `testdata/inputs/tokens/reader.claims.json`
- `testdata/expectations/http/responses.expected.json`

---

### TC-R4WEB-028 Read without a token — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-028 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-4 `GET /Patient/{id}` (`FhirController.Read`) |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | An unauthenticated read returns 401 with the configured Bearer challenge and a `login` OperationOutcome. |

**Trigger**

Start the host as in TC-R4WEB-026, with `testdata/seed-data/patient-baseline-001.json` in the data-store substitute. Send request `patient-001-no-token` from `testdata/inputs/http/requests.json`.

**Preconditions**

- As TC-R4WEB-026, plus the seed patient available to the data-store substitute.

**Expected Response**

As in `unauthorized-no-token-401` of `testdata/expectations/http/responses.expected.json`: status 401, exactly one Bearer `WWW-Authenticate` value starting with `challengePrefix`, body matching `testdata/expectations/http/operationoutcome.unauthorized.json`.

**Resource Verification**

- `none`: rejected before resource access.

**Negative Verification**

- Data-store read calls = 0.
- The response contains no `Patient` resource.

**Data References**

- `testdata/configuration/http-host.local.env.json`
- `testdata/inputs/http/requests.json`
- `testdata/seed-data/patient-baseline-001.json`
- `testdata/expectations/http/responses.expected.json`
- `testdata/expectations/http/operationoutcome.unauthorized.json`

---

### TC-R4WEB-029 Read with wrong audience — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-029 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-4 `GET /Patient/{id}` (`FhirController.Read`) |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | A correctly signed token for another audience is rejected with 401 by the production JWT bearer handler. |

**Trigger**

As TC-R4WEB-028. Mint `<wrong-audience-jwt>` from `testdata/inputs/tokens/wrong-audience.claims.json` and send request `patient-001-wrong-audience`.

**Preconditions**

- As TC-R4WEB-028.

**Expected Response**

As in `unauthorized-invalid-token-401` of `testdata/expectations/http/responses.expected.json`.

**Resource Verification**

- `none`: rejected before resource access.

**Negative Verification**

- Data-store read calls = 0. The response body contains no `Patient` resource.

**Data References**

- `testdata/configuration/http-host.local.env.json`
- `testdata/inputs/http/requests.json`
- `testdata/inputs/tokens/wrong-audience.claims.json`
- `testdata/expectations/http/responses.expected.json`
- `testdata/expectations/http/operationoutcome.unauthorized.json`

---

### TC-R4WEB-030 Read with expired token — boundary

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-030 |
| Category | boundary |
| Entry Point Type | HTTP |
| Entry Point | EP-4 `GET /Patient/{id}` (`FhirController.Read`) |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | A token that expired 600 seconds ago, beyond the default 300-second skew, is rejected with 401. |

**Trigger**

As TC-R4WEB-028. Mint `<expired-jwt>` from `testdata/inputs/tokens/expired.claims.json` and send request `patient-001-expired`.

**Preconditions**

- As TC-R4WEB-028.

**Expected Response**

As in `unauthorized-invalid-token-401` of `testdata/expectations/http/responses.expected.json`.

**Resource Verification**

- `none`: rejected before resource access.

**Negative Verification**

- Data-store read calls = 0.

**Data References**

- `testdata/configuration/http-host.local.env.json`
- `testdata/inputs/http/requests.json`
- `testdata/inputs/tokens/expired.claims.json`
- `testdata/expectations/http/responses.expected.json`
- `testdata/expectations/http/operationoutcome.unauthorized.json`

---

### TC-R4WEB-031 Read without roles — failure

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-031 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-4 `GET /Patient/{id}` (`FhirController.Read`) |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | An authenticated caller with no roles is denied by role-based authorization with 403 and a `forbidden` OperationOutcome. |

**Trigger**

As TC-R4WEB-028. Mint `<no-roles-jwt>` from `testdata/inputs/tokens/no-roles.claims.json` and send request `patient-001-no-roles`.

**Preconditions**

- As TC-R4WEB-028. Roles come from the committed `roles.json`.

**Expected Response**

As in `forbidden-no-roles-403` of `testdata/expectations/http/responses.expected.json`, body matching `testdata/expectations/http/operationoutcome.forbidden.json`.

**Resource Verification**

- `none`: denied before the resource is returned.

**Negative Verification**

- The response body contains no `Patient` resource and does not contain the seed given name `Synthetic`.

**Data References**

- `testdata/configuration/http-host.local.env.json`
- `testdata/inputs/http/requests.json`
- `testdata/inputs/tokens/no-roles.claims.json`
- `testdata/expectations/http/responses.expected.json`
- `testdata/expectations/http/operationoutcome.forbidden.json`

---

### TC-R4WEB-032 Read with reader role — happy path

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-032 |
| Category | happy-path |
| Entry Point Type | HTTP |
| Entry Point | EP-4 `GET /Patient/{id}` (`FhirController.Read`) |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | A `globalReader` caller reads the seeded patient through the full authentication and authorization pipeline on the local secrets branch. |

**Trigger**

As TC-R4WEB-028. Mint `<reader-jwt>` from `testdata/inputs/tokens/reader.claims.json` and send request `patient-001-reader`.

**Preconditions**

- As TC-R4WEB-028.

**Expected Response**

As in `patient-001-200` of `testdata/expectations/http/responses.expected.json`: status 200, `ETag` `W/"1"`, body fields equal to `testdata/seed-data/patient-baseline-001.json`.

**Resource Verification**

- The data-store substitute received exactly 1 read for resource type `Patient`, id `baseline-patient-001`.

**Negative Verification**

- Data-store write calls = 0. Vault providers = 0. Requests to hosts other than `idp.baseline.test` = 0.

**Data References**

- `testdata/configuration/http-host.local.env.json`
- `testdata/inputs/http/requests.json`
- `testdata/inputs/tokens/reader.claims.json`
- `testdata/seed-data/patient-baseline-001.json`
- `testdata/expectations/http/responses.expected.json`

---

### TC-R4WEB-033 Same HTTP contract on the Azure branch — special input

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-033 |
| Category | special-input |
| Entry Point Type | HTTP |
| Entry Point | EP-4 `GET /Patient/{id}` (`FhirController.Read`) |
| Branch | Azure (SQL connection string from the substituted vault) |
| Baseline Status | existing-behavior |
| Description | With the SQL secret supplied by the vault instead of the environment, the unauthenticated and authorized read contracts are identical, including a Unicode patient. |

**Trigger**

Start the host with `testdata/configuration/http-host.azure.env.json`. The vault serves `testdata/inputs/vault/vault.http.secrets.json`, and both `testdata/seed-data/patient-baseline-001.json` and `testdata/seed-data/patient-baseline-002.json` are seeded. Send `patient-001-no-token`, then `patient-002-reader`.

**Preconditions**

- As TC-R4WEB-026. Allowed hosts: `idp.baseline.test` and `baseline-kv.vault.azure.net` (substituted only).

**Expected Response**

- `patient-001-no-token`: as `unauthorized-no-token-401`.
- `patient-002-reader`: as `patient-002-200` of `testdata/expectations/http/responses.expected.json`.

**Resource Verification**

- `IConfiguration["SqlServer:ConnectionString"]` equals the vault value in `testdata/inputs/vault/vault.http.secrets.json`.
- The data-store substitute received exactly 1 read, for `Patient/baseline-patient-002`.

**Negative Verification**

- No response or log contains `BASELINE-SENTINEL-KV-SQL-HTTP`.
- Requests outside the substituted handlers = 0.

**Data References**

- `testdata/configuration/http-host.azure.env.json`
- `testdata/configuration/http-host.local.env.json`
- `testdata/inputs/vault/vault.http.secrets.json`
- `testdata/inputs/http/requests.json`
- `testdata/inputs/tokens/reader.claims.json`
- `testdata/seed-data/patient-baseline-001.json`
- `testdata/seed-data/patient-baseline-002.json`
- `testdata/expectations/http/responses.expected.json`
- `testdata/expectations/http/operationoutcome.unauthorized.json`

---

### TC-R4WEB-034 Data store selection is case-insensitive — special input

| Field | Value |
|-------|-------|
| ID | TC-R4WEB-034 |
| Category | special-input |
| Entry Point Type | Process startup |
| Entry Point | EP-2 `Microsoft.Health.Fhir.Web.Startup.ConfigureServices(IServiceCollection)` |
| Branch | Local |
| Baseline Status | existing-behavior |
| Description | `DataStore=sqlserver` (lower case) selects SQL Server and binds the environment-delivered SQL secret. |

**Trigger**

Apply `testdata/configuration/local.base.env.json` plus variant `datastore-casing` of `testdata/configuration/local.selection-variants.env.json`. Build the host.

**Preconditions**

- SQL boundary substituted. Allowed hosts: none.

**Expected Response**

Host build completes without throwing.

**Resource Verification**

- The `TC-R4WEB-034` section of `testdata/expectations/configuration/conditional-requirements.expected.json` holds.

**Negative Verification**

- Vault providers = 0. Outbound requests = 0.

**Data References**

- `testdata/configuration/local.base.env.json`
- `testdata/configuration/local.selection-variants.env.json`
- `testdata/expectations/configuration/conditional-requirements.expected.json`

---

## Coverage Matrix

| Entry Point | happy-path | boundary | special-input | failure |
|---|---|---|---|---|
| EP-1 composition | 001, 006, 007, 008, 023, 024 | 002, 009, 015 | 003, 004, 005, 010, 020, 025 | 011, 012, 013, 014 |
| EP-2 startup/validation | 021 | 019, 022 | 034 | 016, 017, 018 |
| EP-3 `GET /metadata` | 026 | n/a: no input dimension (parameterless anonymous read) | n/a: the token-in-URL input is the failure case 027 | 027 |
| EP-4 `GET /Patient/{id}` | 032 | 030 | 033 | 028, 029, 031 |

Branch coverage: Local: 001–006, 016–023, 026–032, 034. Azure: 007–013, 024, 033. Gate: 014, 015. Cross-branch: 025.
Baseline status: new-contract = 018, 019. Existing-behavior = all other 32 cases.

## Required Field Checklist (Freeze Gate)

- [x] **ID** unique, formatted `TC-<MODULE>-<NNN>` (`TC-R4WEB-001` … `TC-R4WEB-034`, 34 cases).
- [x] **Category** is one of `happy-path`, `boundary`, `special-input`, `failure`.
- [x] **Entry Point Type** is `Process startup` or `HTTP`, used consistently.
- [x] **Entry Point** is an exact production identifier (EP-1 … EP-4).
- [x] **Trigger** names the input files, `args`, request keys and token templates.
- [x] **Preconditions** enumerated; the referenced seed data exists under `testdata/`.
- [x] **Expected Response** gives an exact status, exception type and message, or a predicate file.
- [x] **Resource Verification** names configuration keys, options, provider lists, vault operations or data-store calls, or `none` with a reason.
- [x] **Negative Verification** present for every failure case and every case with a tripwire.
- [x] **Data References** complete; every path exists (validated mechanically at freeze).

## Coverage Gate

- [x] Every entry point has at least one `happy-path` case.
- [x] Every entry point has at least one `failure` case.
- [x] All four buckets are covered where applicable; the EP-3 exceptions are justified in the matrix.
- [x] Entities use 2–5 representative records: 2 patients, 4 token templates, 6 vault secrets in v1, 7 inventory settings.

## Known Limits (reported, not hidden)

- Live Azure Key Vault authentication, real Kubernetes Secret delivery and rotation, wire compatibility, site-CA trust and a disconnected workload restart cannot be proven with mocks. They are **unverified** by this bundle.
- Cases that need a production credential or vault-transport seam (R4: TC-R4WEB-007–013, 024, 025, 033) must report the seam-dependent assertions as **unverified** if 002 provides no such seam. They must not substitute a test re-implementation.
