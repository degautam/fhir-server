# Baseline Summary — 001-setupBaseline

**Task:** freeze the R4 secrets-configuration behavior baseline and the mocked dependency strategy before the Key Vault → on-site Kubernetes Secrets port.
**Result:** success. The frozen bundle is at `.github/modernize/key-vault-to-on-site-kubernetes-secrets/test-cases/`.
**Session:** `f74a67a9-4ad0-4c32-bdc9-5ccee1227f61` · **Branch:** `modernize/dotnet-20261210062847` (provided by the coordinator; no branch operations performed).
**Skill:** `create-test-baseline`, adapted for .NET. Rulebook (all six files) and `AGENTS.md` applied. No KB applied: `dotnet-azure-keyvault-secret` (trust 419.06) migrates *to* Key Vault and is not applicable; the rulebook takes precedence.

## 1. Snapshot identity (taken before any analysis)

| Item | Value |
|---|---|
| Snapshot location (temporary, read-only) | `%TEMP%\fhir-baseline-snapshot-001-20261210120008` |
| Created | 2026-12-10T12:00:08+05:30 (copy); identity recorded 12:02:32 |
| HEAD commit | `187e20d70b4cf21bcf1c5612f4581f6e97edc635` ("fix(build): support hotfix PR pipelines (#6138)") |
| `src` tree / `test` tree | `191cba71a692c0ba5525dc228bf43f50bfc4c067` / `3cec1e34208bac908326db4a4778d63641320793` |
| `src` staged / unstaged / untracked | none / none / none. Ignored only: build-generated `SqlServer/Features/Schema/Model/*.Generated.net11.0.cs` and `Migrations/122.sql` (copied); `src/Microsoft.Health.Fhir.S3*` contain only stale `bin`/`obj` (not copied) |
| Repository staged at snapshot time | `.github/modernize/**` (plan, rulebook, runbook) and `.github/skills/**`, added by planning; outside `src` |
| Root build inputs copied | `global.json` (SDK 11.0.100, MTP runner), `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`, `nuget.config`, `stylecop.json`, `CustomAnalysisRules*.ruleset`, `xunit.runner.json`, `CodeCoverage.runsettings`, `CodeCoverage.Mtp.settings.xml`, `.editorconfig`, `.gitattributes`, `testauthenvironment.json`, `Microsoft.Health.Fhir.sln`, `R4.slnf`, `AGENTS.md` |
| Test fixtures copied | `test/Configuration`, `test/Microsoft.Health.Fhir.R4.Tests.Integration`, `test/Microsoft.Health.Fhir.Shared.Tests.Integration`, `test/Microsoft.Health.Fhir.R4.Tests.E2E`, `test/Microsoft.Health.Fhir.Shared.Tests.E2E`, `test/Microsoft.Health.Fhir.Shared.Tests.E2E.Common`, `test/Microsoft.Health.Fhir.Shared.Tests.Smart` |
| Verification | 3,257 tracked files hashed with SHA-256: 0 missing, 0 mismatches against the clean HEAD working tree; manifest SHA-256 `4ae2120c17070d754f042ab5f5ca9af4f60cd133e76dbc822d2d93b8d831fccf` |

The live `src`/`test` were never edited by this task (`git status -- src test` was empty before commit).

## 2. Per-module scoping

| Module | Decision | Reason |
|---|---|---|
| `Microsoft.Health.Fhir.R4.Web` (shared `Program.cs`/`Startup.cs`, R4 HTTP surface) | **in scope** (`R4WEB`) | Composes the Key Vault configuration source and consumes the secret-backed settings |
| `Microsoft.Health.Fhir.Api` / `Shared.Api` / `Core` / `SqlServer` / `CosmosDb` / `Azure` | covered through R4WEB entry points; no own spec | Consumers reached only through the R4 host; mocked at their external boundaries |
| R4B / R5 / STU3 web hosts | out of scope | `rulebook/scope.md`: R4 only; shared code must still compile |
| Tools, samples, SmartLauncher | out of scope | No migration-relevant resource access |

## 3. Entry-point inventory

| ID | Entry point | Type |
|---|---|---|
| EP-1 | `Microsoft.Health.Fhir.Web.Program.Main(string[])`: `ConfigureAppConfiguration` (dictionary expansion → `KeyVault:Endpoint` gate → `AddAzureKeyVault(uri, ManagedIdentityCredential(SystemAssigned))` → development-auth source) | Process startup |
| EP-2 | `Microsoft.Health.Fhir.Web.Startup.ConfigureServices` + host start (`AddFhirServer` validation, data-store selection, SQL options) | Process startup |
| EP-3 | `GET /metadata` (`FhirController.Metadata`, anonymous) | HTTP |
| EP-4 | `GET /Patient/{id}` (`FhirController.Read`, JWT bearer + role-based authorization) | HTTP |

Key frozen facts from the source:

- **Source order (lowest → highest):** chained host settings → `appsettings.json` → `appsettings.{Env}.json` → user secrets (Development only) → environment → command line → dictionary expansion (environment only) → Key Vault (only when the endpoint is non-empty) → development-auth (only when `TestAuthEnvironment:FilePath` exists).
- **Endpoint gate:** `string.IsNullOrEmpty`. Whitespace is *not* treated as unset; it throws `UriFormatException`.
- **Vault behavior:** default `KeyVaultSecretManager` (`--` → `:`), disabled secrets skipped, no reload interval (no polling), and a load failure propagates (no fallback).

No direct `SecretClient` use and no Key Vault key operation exist in application code.

## 4. Existing test inventory and conventions

- **Conventions:** xUnit v3 on Microsoft.Testing.Platform (`xunit.v3.mtp-v2`), NSubstitute, AAA, `Given…_When…_Then…`, `[Trait(Traits.OwningTeam, OwningTeam.Fhir)]` + `[Trait(Traits.Category, Categories.X)]`, central package management, shared tests through `.projitems`.
- **Relevant existing tests:** `DictionaryExpansionConfigurationProviderTests`, `FhirSdkProviderConfigurationTests`, `StartupTests`, `StartupScopedFactoryTests`, `DevelopmentIdentityProviderTests`, `FhirServerBuilderAzureRegistrationExtensionsTests`, and the service-backed E2E `BasicAuthTests` (reference only).
- **Gap:** nothing tests `Program.cs` composition or the vault gate.
- The `InProcTestFhirServer` E2E fixture rebuilds configuration itself and needs SQL/Cosmos plus the development IdP, so it must not be reused unchanged.

## 5. Commands and results (all against the snapshot; offline)

| # | Command (cwd = snapshot root) | Result |
|---|---|---|
| 1 | `dotnet build src\Microsoft.Health.Fhir.R4.Web.UnitTests\Microsoft.Health.Fhir.R4.Web.UnitTests.csproj --configuration Release -warnaserror` | Succeeded, 0 warnings, 0 errors (2m11s); SDK 11.0.101 (roll-forward from 11.0.100) |
| 2 | `dotnet build test\Microsoft.Health.Fhir.R4.Tests.Integration\Microsoft.Health.Fhir.R4.Tests.Integration.csproj --configuration Release -warnaserror` | Succeeded, 0 warnings, 0 errors |
| 3 | `dotnet build` (Release, `-warnaserror`) of `Microsoft.Health.Fhir.R4.Api.UnitTests`, `Microsoft.Health.Fhir.Core.UnitTests`, `Microsoft.Health.Fhir.Azure.UnitTests` | All succeeded, 0 warnings, 0 errors |
| 4 | `dotnet test --project src\Microsoft.Health.Fhir.R4.Web.UnitTests\... --configuration Release --no-build --report-trx` | **43/43 passed**, 0 failed, 0 skipped |
| 5 | `dotnet test --project src\Microsoft.Health.Fhir.Core.UnitTests\... --no-build -c Release --report-trx --filter-class *FhirSdkProviderConfigurationTests` | **22/22 passed** |
| 6 | `dotnet test --project src\Microsoft.Health.Fhir.Azure.UnitTests\... --no-build -c Release --report-trx --filter-class *FhirServerBuilderAzureRegistrationExtensionsTests` | **14/14 passed** |
| 7 | `dotnet test --project src\Microsoft.Health.Fhir.Api.UnitTests\Microsoft.Health.Fhir.R4.Api.UnitTests.csproj --no-build -c Release --report-trx` (includes `DictionaryExpansionConfigurationProviderTests`) | **1916/1916 passed** |
| 8 | `appmod-dotnet-build-project` (snapshot R4 Web unit tests, Release; then Debug) | Succeeded, 7/7 projects (both configurations) |
| 9 | `appmod-dotnet-run-test` (snapshot R4 Web unit tests) | First call failed: the tool ran `--no-build` in Debug before a Debug build existed (tool limitation). After the Debug build: **43/43 passed** (the tool's JSON wrapper reported `totalTests: 0`; the MTP output shows 43 succeeded) |
| 10 | Offline probes P1–P5: `dotnet Microsoft.Health.Fhir.R4.Web.dll` with synthetic env, `ASPNETCORE_URLS=http://127.0.0.1:0`, 45 s cap, endpoint unset or malformed only | See below |

**Totals:** 1,995 existing tests passed, 0 failed, 0 skipped. **There are no pre-existing build or test failures** in the affected projects. Integration and E2E suites that need SQL/Cosmos/Azurite were not run (R8); they are not counted as passed.

**Startup probes** (no Key Vault endpoint, no credential call, no Azure host in any log):

| Probe | Input | Observed |
|---|---|---|
| P1 | `KeyVault__Endpoint=not-a-uri` | Exit -532462766; `System.UriFormatException: Invalid URI: The format of the URI could not be determined.`; not listening |
| P2 | `--KeyVault:Endpoint=   ` | Same as P1 |
| P3 | `DataStore=SqlServer`, no SQL connection string | Host start fails: `System.ArgumentNullException: The SQL connection string cannot be null or white space. (Parameter 'options')` from `Microsoft.Health.SqlServer.DefaultSqlConnectionBuilder` (DI resolution at host start, not in `ConfigureServices`) |
| P4 | `FhirServer__CoreFeatures__FhirSdkProvider=Firely` | `InvalidOperationException: 'FhirServer:CoreFeatures:FhirSdkProvider' must be an object, not a single value. Set 'FhirServer:CoreFeatures:FhirSdkProvider:SystemDefault' instead.` |
| P5 | Endpoint unset, synthetic SQL connection string | Host listening (killed at 45 s) |

No probe output contained the sentinel or the synthetic connection string.

## 6. Test case counts

| Module | Category | New | Existing-covered (referenced) |
|---|---|---|---|
| R4WEB | happy-path | 9 | `StartupTests`, `DictionaryExpansionConfigurationProviderTests` |
| R4WEB | boundary | 6 | `DictionaryExpansionConfigurationProviderTests` |
| R4WEB | special-input | 8 | `DictionaryExpansionConfigurationProviderTests` |
| R4WEB | failure | 11 | `FhirSdkProviderConfigurationTests`, `BasicAuthTests` (service-backed reference) |
| **Total** | | **34** | 6 test classes referenced |

By baseline status: 32 existing-behavior, 2 new-contract (TC-R4WEB-018, -019: the SQL-missing startup message must name `SqlServer:ConnectionString`; the baseline message does not). By branch: Local 22, Azure 9, gate 2, cross-branch 1. All 34 carry `Category=SecretsConfiguration`.

The cases are specifications. None was executed in this task, so no pass/fail is claimed for them.

## 7. Frozen bundle (47 files, SHA-256 aggregate `86a4b16cdb5a75963ef84615c46adb4f3d014d6404ee9c27af65a807a4405144`)

- `test-cases.md`: `2b148b6d54d30f4aee6485f0421beb3eec200fbedb2f78e19ef846024b0c2081`
- `infra-decision-table.md`: `0d4446aea19622f695f42da51e3525c47bda1a8df5256c63f2225e4f3b283537`
- `testdata/configuration/` (17): `local.base.env.json`, `endpoint-gate.cases.json`, `local.mixed-case-nesting.env.json`, `local.dictionary-expansion.env.json`, `local.special-values.env.json`, `local.dev-auth.env.json`, `dev-auth-environment.synthetic.json`, `local.missing-sql.env.json`, `local.whitespace-sql.env.json`, `local.identity-env-present.env.json`, `local.disabled-consumers.env.json`, `local.cosmos-selected-no-sql.env.json`, `local.rotation.env.json`, `local.selection-variants.env.json`, `azure.base.env.json`, `http-host.local.env.json`, `http-host.azure.env.json`
- `testdata/inputs/` (13): `vault/` (v1, v2, empty, legacy-fhirsdkprovider, dev-auth, http, boundary-failures), `identity/openid-configuration.json`, `tokens/` (reader, no-roles, wrong-audience, expired), `http/requests.json`
- `testdata/seed-data/` (2): `patient-baseline-001.json`, `patient-baseline-002.json`
- `testdata/expectations/` (13): `configuration/` (local.base, local.mixed-case-nesting, local.dictionary-expansion, local.special-values, provider-order, azure.v1, startup-failures, rotation, conditional-requirements, secret-settings-inventory), `http/` (responses, operationoutcome.unauthorized, operationoutcome.forbidden)

All data is synthetic: `.test` hosts, `BASELINE-SENTINEL-*` markers, no passwords, account keys, SAS, tokens or key material. Signing keys and JWTs are generated at test runtime only.

## 8. Infra decision table (summary)

Mode `mock`, `infra-missing`. All 10 dependencies are **mock** (auth `n/a`): Key Vault transport; managed-identity credential; Kubernetes Secret delivery (simulated by the process environment); SQL Server; Cosmos DB; Blob Storage; Container Registry; Azure OpenAI embeddings; OIDC identity discovery/JWKS; Application Insights/Azure Monitor. In test scope and real: configuration composition, binding, validation, JWT bearer authentication and role-based authorization.

## 9. Freeze-gate validation

A mechanical check of the staged bundle reported 0 errors across these checks:

- All 45 JSON files parse.
- 34 unique sequential IDs.
- All 12 required fields are present in every case.
- Categories and entry-point types are valid.
- Every `testdata/` reference exists and is listed under Data References.
- No dangling JSON cross-references.
- No banned phrasings.
- No secret-like patterns (`Password=`, `AccountKey=`, `SharedAccessSignature`, `sig=`, JWT, PEM, `client_secret`, AWS key, JWK private parameters).
- Coverage: EP-1, EP-2 and EP-4 have all four buckets. EP-3 has happy-path and failure, with justified n/a for the others.

The copy to the live repo was SHA-256 identical (47/47).

## 10. Validation stages

| Stage | Result |
|---|---|
| Build (`appmod-dotnet-build-project`) | ✅ success (snapshot; Release and Debug) |
| CVE (`appmod-dotnet-cve-check`, informational only; CVE work is out of scope) | ⚠️ **unverified**: the tool failed twice with `TypeError: fetch failed` (network). No dependency changed in this task. |
| Consistency (`appmod-consistency-validation`, baseline `187e20d`) | ✅ 0 critical / 0 major / 0 minor. The diff contains only `.github/**` documentation and baseline files; no `src`/`test` change |
| Tests (`appmod-dotnet-run-test`) | ✅ 43/43 (after the Debug build) |
| Completeness (`appmod-completeness-validation`) | ✅ 0 issues. No KB patterns apply. Key Vault references (`Program.cs`, web csproj) are intentionally retained (Azure path kept per `scope.md`) |

## 11. Risks and follow-ups for 002/003

- 002 must expose a production seam for the vault transport/client options and the credential (or keep a testable composition method). Otherwise the seam-dependent assertions in TC-R4WEB-007–013, 024, 025 and 033 are reported **unverified** (rule R4).
- 002 must not change the gate to `IsNullOrWhiteSpace`: a whitespace endpoint must still fail (TC-R4WEB-015), not silently select the local branch.
- The `Program` type is `internal`, with `InternalsVisibleTo` only for `Microsoft.Health.Fhir.R4.Web.UnitTests`. Composition tests in `Microsoft.Health.Fhir.R4.Tests.Integration` need a minimal seam or an additional `InternalsVisibleTo`.
- Live Key Vault authentication, real Kubernetes Secret injection and rotation, wire compatibility, site-CA trust and a disconnected restart remain **unverified** by design.
