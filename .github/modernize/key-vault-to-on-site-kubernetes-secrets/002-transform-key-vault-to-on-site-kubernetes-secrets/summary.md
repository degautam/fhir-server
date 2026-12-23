# Task summary: 002-transform-key-vault-to-on-site-kubernetes-secrets

**Result:** success. Build passed, new unit tests were added, and all unit tests pass.
**Session:** `0e86e4f7-fe94-4da6-891a-39126db4a7cf`. **Branch:** `modernize/dotnet-20261210062847` (provided by the coordinator).
**Skill:** `azure-key-vault-to-secret-store-extension` (project), **generated on site** variant. Rulebook (six files) and `AGENTS.md` applied.
**KB:** no KB fit. `dotnet-azure-keyvault-secret` migrates *to* Key Vault, the wrong direction, so the rulebook and skill were followed.

## What changed

| File | Change |
|---|---|
| `src/Microsoft.Health.Fhir.Shared.Web/IKeyVaultSecretClientFactory.cs` (new, internal) | Seam for the vault credential and `SecretClient`. |
| `src/Microsoft.Health.Fhir.Shared.Web/KeyVaultSecretClientFactory.cs` (new, internal) | Production implementation: system-assigned `ManagedIdentityCredential`, and `new SecretClient(uri, credential)`. An optional `SecretClientOptions` constructor is the transport seam. |
| `src/Microsoft.Health.Fhir.Shared.Web/KeyVaultConfigurationBuilderExtensions.cs` (new, internal) | `AddAzureKeyVaultIfConfigured`. The `string.IsNullOrEmpty` gate is kept. Unset or empty: returns without creating any Azure object. Whitespace or malformed: `InvalidOperationException` naming `KeyVault:Endpoint`, inner `UriFormatException`, thrown before any credential is created. Otherwise: `AddAzureKeyVault(client, new AzureKeyVaultConfigurationOptions())`. |
| `src/Microsoft.Health.Fhir.Shared.Web/Program.cs` | `Main` delegates to `internal CreateWebHostBuilder(args, factory)` and `internal ConfigureAppConfiguration(builder, factory)`. Source order is unchanged: dictionary expansion, then Key Vault (when set), then development-auth. |
| `src/Microsoft.Health.Fhir.Shared.Web/Startup.cs` | With the SQL Server data store selected, a missing or blank `SqlServer:ConnectionString` fails startup with a message that names the setting (and `SqlServer__ConnectionString`), never a value. Nothing is required when Cosmos DB is selected. |
| `src/Microsoft.Health.Fhir.Shared.Web/Microsoft.Health.Fhir.Shared.Web.projitems` | Includes the three new files, so all four hosts compile them. |
| `src/Microsoft.Health.Fhir.R4.Web/Properties/AssemblyInfo.cs` | `InternalsVisibleTo("Microsoft.Health.Fhir.R4.Tests.Integration")`, for task 003. |
| `src/Microsoft.Health.Fhir.Tests.Common/Categories.cs` | `Categories.SecretsConfiguration`. |
| `docs/AzureLocalSecrets.md` (new) | Source selection, secret-setting inventory (names only), environment mapping, platform-owned on-site generation and rotation, restart requirement, gaps, and deferred prerequisites. |
| `src/Microsoft.Health.Fhir.R4.Web.UnitTests/` (4 new files) | `ProgramSecretsConfigurationTests` (10 cases), `StartupRequiredSecretSettingsTests` (7 cases), `FakeKeyVaultHandler`, `EnvironmentVariableScope`. |

Unchanged: packages, committed `appsettings*.json` (Azure defaults, including `KeyVault:Endpoint: null`), the system-assigned identity, Key Vault name mapping, deployment, infrastructure and container files, and the R4B/R5/STU3 host configuration. No Secret Store extension, manifests or scripts were added.

## Verification

| Check (validation.md) | Command / tool | Result |
|---|---|---|
| 1. Build | `appmod-dotnet-build-project` and `dotnet build Microsoft.Health.Fhir.sln -c Release -warnaserror` | All projects compile with 0 warnings. The only errors are 4 from the existing `VerifyExactSdkVersion` target in the E2E csproj files. `global.json` pins SDK 11.0.100 and this machine has 11.0.101, so these errors are environmental and not caused by this change. |
| 2. Existing tests | `dotnet test --project … -c Release --no-build` | R4 Web 43 existing tests (60 total), R4 API 1916/1916, Core `FhirSdkProviderConfigurationTests` 22/22, Azure `FhirServerBuilderAzureRegistrationExtensionsTests` 14/14, and R4B/R5/STU3 Web 43/43 each. No test was deleted or skipped. |
| 3. New tests | `… -- --filter-trait "Category=SecretsConfiguration"` | **17 selected, 17 passed.** `appmod-dotnet-run-test` (Debug): 60/60. |
| 4. Real service | — | Not applicable: the skill names no container. Live Key Vault and Kubernetes delivery are **unverified**. |
| 5. No Azure on the local path | Traced `AddAzureKeyVaultIfConfigured` and `Program`; searched for `Azure.` and Azure host names | The local branch returns before any Azure type is created. Tests assert that the factory and credential get 0 calls and that 0 vault providers are built. |
| 6. No secrets | Diff scan for `Password=`, `AccountKey=`, SAS, `client_secret`, PEM and JWT | None found. Test values are synthetic. |
| 7. Azure path | Mocked Azure-branch tests | Mapping (`--` to `:`, single `-` literal, triple nesting), precedence over environment variables, a disabled secret skipped, the vault provider placed right after dictionary expansion and last, one credential and one client, exactly 1 list operation, a 403 failing startup with no fallback, and an unavailable credential failing startup. |

Consistency against `28849bd9`: 0 critical, 0 major, 3 minor:

- The malformed-endpoint exception is now wrapped.
- The SQL setting is validated earlier and by name.
- `AddAzureKeyVault` uses the equivalent client overload.

Completeness: no KB patterns apply. The remaining Key Vault references are the retained Azure path, which `scope.md` requires.

CVE: **unverified**. `appmod-dotnet-cve-check` failed with `fetch failed`, and `dotnet list package --vulnerable` got a 401 from the feed. No package changed.

**Mocks used:** the credential is an NSubstitute `TokenCredential`, and the vault is `HttpClientTransport` over a fake `HttpMessageHandler` that returns a bearer challenge and synthetic secrets. Environment delivery is simulated with process environment variables, restored after each test. Mocks can't prove wire compatibility or real authentication.

## Coverage of frozen cases (for 003)

The unit level exercises the behavior behind TC-R4WEB-001/002/003/004 (local env, `__` nesting, expansion), 007/009 (mapping, precedence, disabled secret), 008 (order, credential seam), 011/012 (vault 403, credential failure), 014/015 (malformed and whitespace endpoint), 018/019 (SQL setting named), 022 (Cosmos without SQL), 023 (re-composed host reads the new value) and 034 (data store casing). The frozen bundle was not modified. The full host, HTTP and frozen-testdata cases remain task 003's.

## Gaps and deferred items

- No Key Vault key (sign, encrypt or wrap) operations exist in the application, so there is no key gap.
- Rotation: values are read when the process starts. After the platform's on-site rotation, restart the workload. There is no hot reload.
- Deferred to later ports or the platform: SQL login and `DataStore=SqlServer` selection, the disabled ConvertData/ACR and VectorSearch settings, OTLP telemetry, Keycloak, managed-identity replacement, object storage, and site CA, registry, ingress and network controls. The host isn't disconnected-ready yet.
