# Infra Decision Table

> Part of the **frozen baseline bundle** for task `001-setupBaseline`. It records how post-migration tests (task `003-integrationTest`) exercise every external dependency that the R4 secrets-configuration test cases can reach. `003-integrationTest` reuses these decisions as-is and does not re-decide them.

## Metadata

| Field | Value |
|-------|-------|
| Project | Microsoft FHIR Server (`microsoft/fhir-server`) |
| Module | `R4WEB`: `Microsoft.Health.Fhir.R4.Web` host |
| Migration Scope | Azure Key Vault configuration secrets → Kubernetes Secrets created on site, delivered as environment variables (Azure Local); Azure Key Vault path retained (Azure) |
| Integration Test Environment | mock |
| Created At | 2026-12-10 |
| `infra/` Snapshot | infra-missing (no `infra/` folder at repository root at commit `187e20d70b4cf21bcf1c5612f4581f6e97edc635`) |
| Status | baseline (frozen) |

Mode source: the task requirements and the plan state "classify every external dependency as mocked" and "do not provision resources, use real credentials, contact Azure, or run containers/emulators". No interactive confirmation tool was available, so the mode was taken from those binding requirements.

## Decision Table

| Dependency | Infra Match | Decision | Auth Method | Reason |
|---|---|---|---|---|
| Azure Key Vault secrets (`KeyVault:Endpoint`; synthetic vault `https://baseline-kv.vault.azure.net/`, list and get-secret operations) | No | mock | n/a | infra-missing; mode is mock and Key Vault has no emulator, so the vault transport is substituted and serves `testdata/inputs/vault/*.json`. |
| Microsoft Entra ID managed-identity token endpoint (system-assigned identity used by the vault credential) | No | mock | n/a | infra-missing; mode is mock and real credentials are prohibited, so the credential is substituted at the production seam and returns a synthetic token or a synthetic failure. |
| Kubernetes Secrets created on site, injected through Recipe Pack `containerEnvFromSecrets` (process environment `Section__Key`) | No | mock | n/a | infra-missing; no cluster is allowed, so delivery is simulated by setting and restoring process environment variables from `testdata/configuration/*.env.json` (rule R6). |
| SQL Server / Azure SQL Database (`SqlServer:ConnectionString`, synthetic host `sql.baseline.test`) | No | mock | n/a | infra-missing; mode is mock and containers are prohibited, so the SQL connection and data-store boundary are substituted and no connection is opened. |
| Azure Cosmos DB (`CosmosDb:Host`, used only when `DataStore=CosmosDb`) | No | mock | n/a | infra-missing; mode is mock and the emulator is prohibited, so the Cosmos client boundary is substituted (TC-R4WEB-022) and is a zero-call tripwire elsewhere. |
| Azure Blob Storage (export `FhirServer:Operations:Export:*`, integration `FhirServer:Operations:IntegrationDataStore:*`) | No | mock | n/a | infra-missing; mode is mock and Azurite is prohibited, so storage client construction is a zero-count tripwire and no case performs export or import. |
| Azure Container Registry (`FhirServer:Operations:ConvertData:*`, `FhirServer:ArtifactStore:OciArtifacts`) | No | mock | n/a | infra-missing; conversion is disabled in the inputs, so registry traffic is a zero-request tripwire. |
| Azure OpenAI / Foundry embedding endpoint (`FhirServer:CoreFeatures:VectorSearch:Embedding:*`) | No | mock | n/a | infra-missing; vector search is disabled in the inputs, so embedding-client registration and requests are zero-count tripwires. |
| OIDC identity discovery for the JWT bearer handler and `OidcDiscoveryService` (synthetic authority `https://idp.baseline.test`: `.well-known/openid-configuration` and JWKS) | No | mock | n/a | infra-missing; mode is mock and real identity providers are prohibited, so the backchannel and the OIDC named HttpClient are substituted with `testdata/inputs/identity/openid-configuration.json` and a runtime JWKS. |
| Application Insights / Azure Monitor telemetry exporters (`Telemetry:*`) | No | mock | n/a | infra-missing; telemetry is disabled through `Telemetry:Provider=None`, so exporter registration and ingestion requests are zero-count tripwires. |

## Substitution Points (guidance for 003; does not change any Decision)

| Dependency | Where to substitute | What must stay real |
|---|---|---|
| Key Vault transport | The vault client's HTTP pipeline transport (or an equivalent production seam that 002 introduces for the vault client options). Serve the list and get-secret responses from `testdata/inputs/vault`. | The vault configuration source, secret-name mapping (`--` → `:`), enabled-flag filtering, provider ordering. |
| Managed-identity credential | A production credential seam (factory or delegate) that 002 introduces or keeps. If none exists, credential-dependent assertions are **unverified** (rule R4). | The decision to construct the credential only on the Azure branch. |
| Kubernetes Secret delivery | The process environment (rule R6). | `EnvironmentVariablesConfigurationProvider`, dictionary expansion, binding, startup validation. |
| SQL Server | The data-store and SQL connection boundaries resolved from DI (for example the `IFhirDataStore`, search-parameter status and schema-initialization collaborators), via `ConfigureTestServices`. | `Startup.ConfigureServices`, data-store selection by `DataStore`, the SQL options binding, startup validation of the connection-string setting. |
| Cosmos DB | The Cosmos client factory or initializer resolved from DI. | Data-store selection, absence of SQL requirement. |
| Identity discovery | `JwtBearerOptions.BackchannelHttpHandler` and the named HttpClient `DefaultTokenIntrospectionService.OidcConfigurationHttpClientName`. | `JwtBearerHandler`, token validation (issuer, audience, lifetime, signature), `RoleBasedFhirAuthorizationService`, `roles.json`. |
| Telemetry, Blob, ACR, embeddings | Not initialized by the inputs. Assert zero registrations and requests. | The configuration-driven decisions that keep them disabled. |

## Not External Dependencies (stay real, in-process)

- ASP.NET Core hosting, `Microsoft.AspNetCore.TestHost` (replaces Kestrel only), configuration providers, options binding, MVC, FHIR request pipeline, audit middleware, `AccessTokenUrlValidationMiddleware`.
- The production development identity provider (OpenIddict, in memory) is **disabled** in every HTTP case. It is enabled only as a configuration source in TC-R4WEB-006 and TC-R4WEB-008, to freeze source ordering.

## Verification Limits

All decisions are `mock`, so the following stay **unverified** and must be reported that way, never as passed: live Key Vault authentication and authorization; real Kubernetes Secret injection and platform rotation; SQL/Cosmos/Blob wire compatibility; site-CA trust; a disconnected workload restart.
