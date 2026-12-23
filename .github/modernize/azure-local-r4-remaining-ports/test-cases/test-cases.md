# Test Cases — R4 Azure Local ports 2–7 (telemetry, sign-in, service credentials, object storage, SQL, hosting)

> **FROZEN behavioral specification.** This file, `infra-decision-table.md` and `testdata/` form the baseline bundle of task `001-setupBaseline` of `.github/modernize/azure-local-r4-remaining-ports/plan.md`. The integration-test tasks `003`, `005`, `007`, `009`, `011` and `013` consume them **unchanged**. Any change needs an explicit unfreeze → amend → re-validate → re-freeze cycle, recorded in the plan folder. No test code was generated in the baseline phase.
>
> **Scoping rule:** only entry points of the R4 web host (`src/Microsoft.Health.Fhir.R4.Web`, which compiles the shared `src/Microsoft.Health.Fhir.Shared.Web` sources and reaches Shared.Api, Api, Core, Azure and SqlServer code through its DI container) and its deployment definition are covered. R4B/R5/STU3 hosts are out of scope (`rulebook/scope.md`). There is **one** bundle with **one section per port**, as the task requires; each section has its own ID prefix and selection trait.

## Metadata

| Field | Value |
|-------|-------|
| Project | Microsoft FHIR Server (`microsoft/fhir-server`) |
| Module | `R4WEB`: `Microsoft.Health.Fhir.R4.Web` host and its deployment definition |
| Migration Scope | Azure and Azure Local mode. Ports: Application Insights/Azure Monitor → OTLP (`TC-OTEL`); Entra ID → Keycloak OIDC (`TC-KC`); managed identity → Keycloak service account / native credentials (`TC-MI`); Azure Blob → SeaweedFS S3 (`TC-S3`); Azure SQL + Entra/MI → SQL Server container with SQL login (`TC-SQL`); App Service/Container Apps → AKS (Arc) with Radius (`TC-HOST`). Azure defaults unchanged; Azure Local selected by configuration; no fallback to Azure. |
| Created At | 2026-12-10 |
| Status | baseline (frozen) |
| Source identity | commit `2085be6c58dcadd47940d5a3d9b7b2596d361536`, root tree `1b4640950a1676aa61995047b0a9c7bd6ac6eb71`, `src` tree `59dc3825b7da60ee3f1f1b2651509f63fa8ada6b`, `test` tree `510bb8e297da62ca6f59f97452ec4dfc9a6a7a98`; analysed from a read-only snapshot outside the repository (see `../001-setupBaseline/baseline-summary.md`) |
| Testing Conventions | xUnit v3 (`xunit.v3.mtp-v2`) on Microsoft.Testing.Platform; NSubstitute; Arrange-Act-Assert; method names `Given<State>_When<Action>_Then<Outcome>`; class traits `[Trait(Traits.OwningTeam, OwningTeam.Fhir)]` and `[Trait(Traits.Category, Categories.<X>)]`; central package management; environment-mutating tests in one non-parallel collection (as `SecretsConfigurationCollection`) |
| Selection traits | `TC-OTEL` → `Categories.TelemetryOtlp`; `TC-KC` → `Categories.KeycloakAuthentication`; `TC-MI` → `Categories.ServiceCredentials`; `TC-S3` → `Categories.S3ObjectStorage`; `TC-SQL` → `Categories.SqlServerContainer`; `TC-HOST` → `Categories.AzureLocalHosting` (add each constant, value = its name, to `src/Microsoft.Health.Fhir.Tests.Common/Categories.cs` in the owning task) |
| Target test projects | Composition-level: `src/Microsoft.Health.Fhir.R4.Web.UnitTests`. Host-level and HTTP: `test/Microsoft.Health.Fhir.R4.Tests.Integration` (reuse or generalize the Key Vault port's `SecretsConfiguration` helpers: `R4HostComposer`, `OutboundRequestTripwire`, `ProcessEnvironmentScope`, `CapturingLoggerProvider`, `IdentityDiscoveryHandler`, without changing the 43 `SecretsConfiguration` results). Static deployment checks: `test/Microsoft.Health.Fhir.R4.Tests.Integration` (file reads only). |

## Baseline Status Semantics

- **existing-behavior**: observed in the frozen snapshot (source reading, existing tests, or offline probe P-SQL). Must pass before and after every port. Azure-branch cases in this group prove that the Azure path still works (`rulebook/validation.md` #7).
- **new-contract**: required by the plan, the rulebook and the port's skill, but **not present** in the snapshot. Each such case records the baseline-observed behavior so the difference stays visible. This bundle makes **no claim** that the Azure Local behavior already exists.

## Execution Rules (binding on every case)

| # | Rule |
|---|---|
| R1 | **Real code in scope.** `Program.CreateWebHostBuilder`/`ConfigureAppConfiguration`, configuration binding, `Startup.ConfigureServices`/`Configure`, `AddFhirServer` and its modules, startup validation, `SecurityModule`, the production JWT bearer handler, `RoleBasedFhirAuthorizationService`, the MVC pipeline, `GetSmartConfigurationHandler`, `OidcDiscoveryService`, health checks, forwarded-headers setup and every production implementation selected by configuration (telemetry, credential, storage, SQL connection builder) run unmodified. Test code must not re-implement selection, validation, name mapping or claim handling. |
| R2 | **Mock only external boundaries**, exactly as `infra-decision-table.md` says. A mock sits at the transport (`HttpMessageHandler`, SDK transport/pipeline, client initializer) or at the store interface (`IFhirDataStore`, `ISearchService`, `ISqlConnectionBuilder` *only in non-SQL sections*). |
| R3 | **Outbound tripwire.** Record every outbound HTTP request through the substituted handlers **and** process-wide through the `HttpHandlerDiagnosticListener` DiagnosticListener (`testdata/expectations/host/outbound-tripwire.hosts.json`). A local-branch case fails if any request goes to a host outside its section's allowed list or to any forbidden host/suffix (Azure hosts, IMDS `169.254.169.254`, the synthetic Entra/ingestion hosts). Azure-branch cases allow only the hosts listed for Azure, and only through substitutes. |
| R4 | **Construction tripwires.** Counts of Azure credentials (`ManagedIdentityCredential`, `DefaultAzureCredential`, any `Azure.Identity` type), Azure SDK clients (`BlobServiceClient`, `SecretClient`, `TelemetryClient`, Azure Monitor exporter, `CosmosClient`) and SQL access tokens must be observed at a production seam (factory, delegate or DI registration). If a port provides no seam for a count, report that assertion as **UNVERIFIED**, never as passed. Do not count through test-only re-implementations. |
| R5 | **No disclosure.** Capture all log records (test `ILoggerProvider`) and the full exception chain. Neither may contain `BASELINE-SENTINEL`, any `{{RANDOM:…}}` value, the content of any temporary mounted file, or a minted token. Exceptions: values a case reads back on purpose through `IConfiguration`/options, and the `SqlConnection.ConnectionString` that TC-SQL parses. |
| R6 | **Process environment isolation.** Snapshot the whole process environment before Arrange; apply the case's base file then overlay (`unset` first, then `set`); restore after the case (also on failure) and assert that the restored environment equals the snapshot. Environment-mutating cases share one non-parallel xUnit collection. |
| R7 | `ASPNETCORE_ENVIRONMENT=Production` unless a case says otherwise (no user secrets; errors rendered as FHIR `OperationOutcome`). |
| R8 | **No real services.** No cloud sign-in, real credential, Kubernetes, `rad`, container, emulator, Azurite, database, real collector, real Keycloak, real SeaweedFS or outbound network. A case that cannot run without one is reported **UNVERIFIED**, never passed. Wire compatibility with the real services is UNVERIFIED for every section (validation.md #4). |
| R9 | **Restart semantics.** A "restart" disposes the composed host and composes a new one in the same process, without `IConfigurationRoot.Reload()`. |
| R10 | **Tokens.** Tokens are minted at runtime from `testdata/inputs/tokens/tokens.claims.json` with in-memory RSA keys whose public halves are served only by the substituted JWKS endpoint. Key material and tokens are never written to disk or logs. The development identity provider stays disabled; authentication handlers are not substituted. |
| R11 | **Selection count.** Run each section with `-- --filter-trait "Category=<Trait>"` (Microsoft.Testing.Platform). Assert and report a non-zero selected count. Task 013 reruns all six traits plus `SecretsConfiguration`. |
| R12 | **Paths and placeholders.** Every `testdata/...` path is relative to this folder (`.github/modernize/azure-local-r4-remaining-ports/test-cases/`). Link the files unchanged into the test output (as the Key Vault port does with `<None Include="..\..\.github\modernize\azure-local-r4-remaining-ports\test-cases\testdata\**\*" LinkBase="AzureLocal\testdata" CopyToOutputDirectory="PreserveNewest" />`); never edit them. `{{RANDOM:<n>}}` = `BASELINE-SENTINEL-<n>-<32 hex>` generated in memory; `{{RANDOM_BASE64:<n>}}` = 64 random bytes base64; `{{TEMP_FILE:<n>}}` = a per-test temporary file created as `testdata/inputs/credentials/mounted-files.json` describes; `{{TEMP_PATH_NOT_CREATED:<n>}}` = a temporary path that does not exist. `#<name>` after a file path selects the named entry inside that file. |
| R13 | **Azure twin.** Every local new-contract case that names an Azure twin runs the twin in the same test class; the twin must pass unchanged (Azure path still works). |
| R14 | **When executable.** A section's new-contract cases are expected to fail before their port lands. They are executed by the port's integration-test task (`TC-OTEL` 003, `TC-KC` 005, `TC-MI` 007, `TC-S3` 009, `TC-SQL` 011, `TC-HOST` 013). Existing-behavior cases may be executed earlier. |

## Existing Test Coverage

These existing tests are referenced, not duplicated. All passed on the frozen snapshot unless noted (`../001-setupBaseline/baseline-summary.md`).

| Entry Point / Unit | Existing Test (FQ name) | Categories Covered |
|---|---|---|
| Telemetry provider selection in `Startup.ConfigureServices` (section absent, `None`, missing connection info, Application Insights, OpenTelemetry/Azure Monitor, SQL pool metrics) | `Microsoft.Health.Fhir.Shared.Web.UnitTests.StartupTests` (`GivenAppSettings_When…` methods; R4 importer `Microsoft.Health.Fhir.R4.Web.UnitTests`) | happy-path, boundary |
| Azure Monitor log enrichment | `Microsoft.Health.Fhir.Shared.Web.UnitTests.AzureMonitorOpenTelemetryLogEnricherTests` | happy-path, special-input |
| Program composition, Key Vault gate, required SQL setting | `Microsoft.Health.Fhir.R4.Web.UnitTests.ProgramSecretsConfigurationTests`, `…StartupRequiredSecretSettingsTests` | happy-path, boundary, failure |
| Host-level HTTP 401/403/200 with synthetic IdP; token in query string → 400 | `Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration.R4HostHttpContractTests` (`Category=SecretsConfiguration`) | happy-path, failure |
| AAD SMART proxy controller and feature filter | `Microsoft.Health.Fhir.Api.UnitTests.Controllers.AadSmartOnFhirProxyControllerTests`, `…AadSmartOnFhirProxyMvcTests`, `…Features.ActionResults.AadSmartOnFhirProxyFeatureFilterAttributeTests` | happy-path, failure |
| SMART configuration, security provider, OIDC discovery | `Microsoft.Health.Fhir.Core.UnitTests.Features.Conformance.GetSmartConfigurationHandlerTests`, `Microsoft.Health.Fhir.Api.UnitTests.Features.Security.SecurityProviderTests`, `Microsoft.Health.Fhir.Core.UnitTests.Features.Security.OidcDiscoveryServiceTests` | happy-path, failure |
| Claims: principal claims, fhirUser, SMART scopes | `Microsoft.Health.Fhir.Core.UnitTests.Features.Security.PrincipalClaimsExtractorTests`, `…Features.Context.FhirUserClaimParserTests`, `Microsoft.Health.Fhir.Api.UnitTests.Features.Smart.SmartClinicalScopesMiddlewareTests` | happy-path, special-input |
| Forwarded headers options | `Microsoft.Health.Fhir.Api.UnitTests.Registration.ForwardedHeadersConfigurationTests` | happy-path, boundary, failure |
| Health checks | `Microsoft.Health.Fhir.Api.Features.Health.StorageInitializedHealthCheckTests`, `Microsoft.Health.Fhir.Api.UnitTests.Features.Health.ImproperBehaviorHealthCheckTests` | happy-path, failure |
| Export/import initializer selection (URI → managed identity, otherwise connection string) | `Microsoft.Health.Fhir.Azure.UnitTests.FhirServerBuilderAzureRegistrationExtensionsTests` (14) | happy-path, boundary |
| Azure export destination (connect, write, commit, 412 handling) | `Microsoft.Health.Fhir.Azure.UnitTests.ExportDestinationClient.AzureExportDestinationClientTests` (20), `…AzureAccessTokenClientInitializerTests`, `…AzureConnectionStringClientInitializerTests` | happy-path, boundary, failure |
| Azure import client (properties, ranged read stream, blocks, leases) | `Microsoft.Health.Fhir.Azure.UnitTests.IntegrationDataStore.AzureBlobIntegrationDataStoreClientTests` (24), `…AzureBlobSourceStreamTests` (18), `…AzureAccessTokenClientInitializerV2Tests`, `…AzureConnectionStringClientInitializerV2Tests` | happy-path, boundary, failure |
| Anonymization configuration fetch (Blob and ACR) | `Microsoft.Health.Fhir.Azure.UnitTests.AnonymizationConfigurationArtifactProviderTests` (12; ACR cases skip without pipeline identity) | happy-path, failure |
| ACR token provider / Azure OpenAI embeddings | `Microsoft.Health.Fhir.Azure.UnitTests.ContainerRegistry.AzureContainerRegistryAccessTokenProviderTests`, `…SemanticSearch.AzureFoundryEmbeddingClientTests` | happy-path, failure |
| SQL data store, retry service, export/import orchestration | `Microsoft.Health.Fhir.SqlServer.UnitTests.*` (1,658; 139 fail on this machine's UTC+05:30 time zone, pre-existing, see summary) | happy-path, failure |
| `/health/check` against a service-backed server | `Microsoft.Health.Fhir.Tests.E2E.Rest.HealthTests` (needs SQL/Cosmos; reference only) | happy-path |

**Gaps (filled below):** no test composes the R4 host with an OTLP exporter, a Keycloak-shaped issuer, a non-Azure service credential, an S3 store, a SQL login built from Radius connection values, or the full Azure Local hosting configuration; no test checks a Radius definition.

## Entry-Point Inventory

| ID | Entry Point | Type | Source (file:symbol) | Covered by |
|---|---|---|---|---|
| EP-1 | `Microsoft.Health.Fhir.Web.Program.CreateWebHostBuilder(string[], IKeyVaultSecretClientFactory)` + `Startup.ConfigureServices` (host composition and startup validation) | Process startup | `src/Microsoft.Health.Fhir.Shared.Web/Program.cs:33`, `Startup.cs:67` | existing `StartupTests`, `ProgramSecretsConfigurationTests`; TC-OTEL-001…004, 006…009; TC-MI-001, 004, 005, 009; TC-S3-001, 016, 017; TC-SQL-004, 006…010; TC-HOST-003, 004 |
| EP-2 | `GET /metadata` (`FhirController.Metadata`, anonymous) | HTTP | `src/Microsoft.Health.Fhir.Shared.Api/Controllers/FhirController.cs` | existing `R4HostHttpContractTests` (incl. token-in-query → 400); TC-OTEL-005, TC-OTEL-010, TC-HOST-004 |
| EP-3 | `GET /Patient/{id}` (`FhirController.Read`, JWT bearer + role-based authorization) | HTTP | same | existing `R4HostHttpContractTests`; TC-KC-001…009, TC-KC-012, TC-MI-005, TC-HOST-004 |
| EP-4 | `GET /.well-known/smart-configuration` (`GetSmartConfigurationHandler`) | HTTP | `src/Microsoft.Health.Fhir.Core/Features/Conformance/GetSmartConfigurationHandler.cs:43` | TC-KC-010, TC-KC-011, TC-KC-013, TC-HOST-002 |
| EP-5 | `GET /AadSmartOnFhirProxy/authorize` (`AadSmartOnFhirProxyController.Authorize`) | HTTP | `src/Microsoft.Health.Fhir.Api/Controllers/AadSmartOnFhirProxyController.cs:127` | existing proxy tests (happy-path on Azure); TC-KC-014 |
| EP-6 | `GET /health/check` (`MapHealthChecks`, anonymous) | HTTP | `src/Microsoft.Health.Fhir.Api/Registration/FhirServerApplicationBuilderExtensions.cs:66` | TC-HOST-001, TC-HOST-008 |
| EP-7 | `IAccessTokenProvider.GetAccessTokenForResourceAsync(Uri, CancellationToken)` and `Azure.Core.TokenCredential.GetTokenAsync(TokenRequestContext, CancellationToken)` resolved from the composed host | Public method | `src/Microsoft.Health.Fhir.Core/Features/Operations/IAccessTokenProvider.cs`, `src/Microsoft.Health.Fhir.Shared.Api/Modules/IdentityModule.cs:19` | TC-MI-002, 003, 006, 007, 008, 010 |
| EP-8 | `IExportDestinationClient.ConnectAsync` / `WriteFilePart` / `Commit` / `CommitFile` resolved from the composed host | Public method | `src/Microsoft.Health.Fhir.Core/Features/Operations/Export/ExportDestinationClient/IExportDestinationClient.cs` | existing Azure tests; TC-S3-002…006 |
| EP-9 | `IIntegrationDataStoreClient.GetPropertiesAsync` / `DownloadResource` / `PrepareResourceAsync` / `UploadBlockAsync` / `CommitAsync` / `AppendCommitAsync` / `TryAcquireLeaseAsync` / `TryReleaseLeaseAsync` resolved from the composed host | Public method | `src/Microsoft.Health.Fhir.Core/Features/Operations/IIntegrationDataStoreClient.cs` | existing Azure tests; TC-S3-007…012, TC-S3-018 |
| EP-10 | `IArtifactProvider.FetchAsync(ExportJobRecord, Stream, CancellationToken)` (anonymization configuration) resolved from the composed host | Public method | `src/Microsoft.Health.Fhir.Azure/AnonymizationConfigurationArtifactProvider.cs:68` | existing Azure tests; TC-S3-013…015 |
| EP-11 | `Microsoft.Health.SqlServer.ISqlConnectionBuilder.GetSqlConnection(string, int?)` resolved from the composed host (connection never opened) | Public method | package `Microsoft.Health.SqlServer` 13.0.5, registered by `FhirServerBuilderSqlServerRegistrationExtensions.cs:60` | TC-SQL-001, 002, 003, 005 (failure side: TC-SQL-004/006/008 stop before EP-11 can be reached) |
| EP-12 | Deployment definition: `build/docker/Dockerfile`, `samples/templates/**`, new Radius `app.bicep` | Deployment definition | files listed in `testdata/expectations/host/hosting.expected.json#static` | TC-HOST-005, 006, 007, 009 |

## Section TC-OTEL — Application Insights / Azure Monitor → OpenTelemetry over OTLP (port 002, tests 003)

Selection (new-contract, `config-contract.md`, skill `application-insights-to-opentelemetry-otlp`, rulebook precedence): `Telemetry__Exporter` (`Telemetry:Exporter`) = `Otlp` → OTLP exporter to `OTEL_EXPORTER_OTLP_ENDPOINT` for traces, metrics and logs, and no Application Insights / Azure Monitor registration; `None` → no exporter; unset → **today's `Telemetry:Provider` behavior unchanged** (Azure default; the rulebook's "Azure defaults unchanged" overrides the skill's "fail when unset"); any other value → startup fails naming the setting. Value matching is case-insensitive. Expectations: `testdata/expectations/otel/telemetry-selection.expected.json`.

### TC-OTEL-001 Azure Application Insights stays selected by default settings — happy-path

| Field | Value |
|---|---|
| ID | TC-OTEL-001 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 `Program.CreateWebHostBuilder(args, factory)` → `Startup.ConfigureServices` |
| Description | With the Azure telemetry settings and no `Telemetry__Exporter`, Application Insights is registered exactly as today and no OTLP exporter exists. |
| Baseline Status | existing-behavior |
| Trigger | Apply `testdata/configuration/otel.overlays.json#azure-appinsights`; compose the host (build, do not start). |
| Preconditions | Boundaries substituted per infra table; tripwire armed. |
| Expected Response | Host builds without exception. |
| Resource Verification | Service collection matches `selections.azure-appinsights` (appInsights=true, azureMonitor=false, otlp=false). |
| Negative Verification | No OTLP exporter registration; no outbound request to any host (Application Insights channel delivery is mocked; delivery itself is UNVERIFIED). |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/configuration/azure.base.env.json`, `testdata/expectations/otel/telemetry-selection.expected.json` |

### TC-OTEL-002 Azure Monitor OpenTelemetry stays selected — happy-path

| Field | Value |
|---|---|
| ID | TC-OTEL-002 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | `Telemetry__Provider=OpenTelemetry` with a connection string and no `Telemetry__Exporter` keeps `UseAzureMonitor` with resource attribute `service.name = Microsoft FHIR Server`. |
| Baseline Status | existing-behavior |
| Trigger | Apply `otel.overlays.json#azure-monitor-otel`; compose the host. |
| Preconditions | As TC-OTEL-001. |
| Expected Response | Host builds without exception. |
| Resource Verification | Matches `selections.azure-monitor-otel` (azureMonitor=true, otlp=false, serviceName). |
| Negative Verification | No Application Insights SDK registration; no OTLP exporter. |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/expectations/otel/telemetry-selection.expected.json` |

### TC-OTEL-003 OTLP exporter selected on Azure Local — happy-path

| Field | Value |
|---|---|
| ID | TC-OTEL-003 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | `Telemetry__Exporter=Otlp` with `OTEL_EXPORTER_OTLP_ENDPOINT` registers OTLP export for traces, metrics and logs to that endpoint, keeps `service.name`, and registers no Azure telemetry. Azure twin: TC-OTEL-002. |
| Baseline Status | new-contract — baseline observed: value ignored, no exporter registered (`selections.local-otlp.baselineObserved`). |
| Trigger | Apply `otel.overlays.json#local-otlp`; compose and start the host; send `inputs/http/requests.json#metadata`; dispose the host (forces a flush). |
| Preconditions | OTLP transport substituted with `inputs/http/otlp-collector.responses.json#acceptAll` (http/protobuf); tripwire allows only `otel-collector.baseline.test:4318`. |
| Expected Response | Host starts; `GET /metadata` → 200. |
| Resource Verification | Matches `selections.local-otlp`; at least one request reached the substituted collector on a path in `expectedPaths`. If the port exposes no transport seam for the OTLP exporter, the "reached the collector" bullet is UNVERIFIED and only the registration bullet is asserted. |
| Negative Verification | Zero registrations with `ApplicationInsights` or `AzureMonitor` in the implementation type name; zero requests to forbidden hosts; the endpoint value is not logged. |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/configuration/azlocal.base.env.json`, `testdata/inputs/http/otlp-collector.responses.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/otel/telemetry-selection.expected.json`, `testdata/expectations/host/outbound-tripwire.hosts.json` |

### TC-OTEL-004 Exporter value is case-insensitive — boundary

| Field | Value |
|---|---|
| ID | TC-OTEL-004 |
| Category | boundary |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | `Telemetry__Exporter=otlp` (lower case) selects OTLP exactly like `Otlp`. |
| Baseline Status | new-contract |
| Trigger | Apply `otel.overlays.json#local-otlp-lowercase`; compose the host. |
| Preconditions | As TC-OTEL-003 (no request sent). |
| Expected Response | Host builds without exception. |
| Resource Verification | Matches `selections.local-otlp-lowercase`. |
| Negative Verification | No Azure telemetry registration. |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/expectations/otel/telemetry-selection.expected.json` |

### TC-OTEL-005 `None` registers no exporter and the host serves requests — boundary

| Field | Value |
|---|---|
| ID | TC-OTEL-005 |
| Category | boundary |
| Entry Point Type | HTTP |
| Entry Point | EP-2 `GET /metadata` |
| Description | A site without a collector (`Telemetry__Exporter=None`) runs with no telemetry exporter of any kind. |
| Baseline Status | new-contract (baseline observes the same registrations because the value is ignored) |
| Trigger | Apply `otel.overlays.json#local-none`; start the host; send `requests.json#metadata`. |
| Preconditions | Tripwire allows no host. |
| Expected Response | 200, `application/fhir+json`, body `resourceType = CapabilityStatement`, `fhirVersion = 4.0.1`. |
| Resource Verification | Matches `selections.local-none`. |
| Negative Verification | Zero outbound requests. |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/otel/telemetry-selection.expected.json` |

### TC-OTEL-006 OTLP selected without endpoint fails at startup — failure

| Field | Value |
|---|---|
| ID | TC-OTEL-006 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | `Otlp` without `OTEL_EXPORTER_OTLP_ENDPOINT`, or with a whitespace value, fails startup naming the variable. Two theory rows: `local-otlp-missing-endpoint`, `local-otlp-blank-endpoint`. |
| Baseline Status | new-contract — baseline: host composes without error. |
| Trigger | Apply the overlay; compose the host. |
| Preconditions | Tripwire armed. |
| Expected Response | Composition throws as in `startupFailures.<row>` (type, `messageMustContain`, `messageMustNotContain`). |
| Resource Verification | none — startup stops before any exporter or client is created. |
| Negative Verification | No Azure telemetry registered as a fallback; zero outbound requests; no `BASELINE-SENTINEL` text in logs or exception chain. |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/expectations/otel/telemetry-selection.expected.json` |

### TC-OTEL-007 Unknown exporter value fails at startup without echoing it — failure

| Field | Value |
|---|---|
| ID | TC-OTEL-007 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | `Telemetry__Exporter=BASELINE-SENTINEL-EXPORTER-zipkin` fails startup naming `Telemetry__Exporter` (or `Telemetry:Exporter`) without the value. |
| Baseline Status | new-contract — baseline: value ignored. |
| Trigger | Apply `otel.overlays.json#invalid-exporter`; compose the host. |
| Preconditions | none |
| Expected Response | As `startupFailures.invalid-exporter` and `messageNameRule`. |
| Resource Verification | none — startup stops before registration completes. |
| Negative Verification | Value not in message, logs or inner exceptions; no exporter registered; zero outbound requests. |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/expectations/otel/telemetry-selection.expected.json` |

### TC-OTEL-008 Azure Local selection wins over leftover Azure settings — special-input

| Field | Value |
|---|---|
| ID | TC-OTEL-008 |
| Category | special-input |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | With `Otlp` selected, leftover `Telemetry__Provider=OpenTelemetry`, `Telemetry__ConnectionString` and `APPLICATIONINSIGHTS_CONNECTION_STRING` do not register Azure Monitor or Application Insights (`targets.md`). |
| Baseline Status | new-contract — baseline: Azure Monitor registered, OTLP absent. |
| Trigger | Apply `otel.overlays.json#local-otlp-with-azure-settings`; compose the host. |
| Preconditions | none |
| Expected Response | Host builds without exception. |
| Resource Verification | Matches `selections.local-otlp-with-azure-settings`. |
| Negative Verification | Zero `ApplicationInsights`/`AzureMonitor` registrations; zero requests to `ingest.baseline.test`. |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/expectations/otel/telemetry-selection.expected.json` |

### TC-OTEL-009 Prometheus metrics stay available next to OTLP — happy-path

| Field | Value |
|---|---|
| ID | TC-OTEL-009 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 (`PrometheusMetricsServicesCollectionExtensions.AddPrometheusMetrics`) |
| Description | `PrometheusMetrics__enabled=true` still registers `PrometheusMetricsServer` (path `/metrics`) when OTLP is selected, so the site's Prometheus can scrape it. |
| Baseline Status | existing-behavior for Prometheus; new-contract for the OTLP part |
| Trigger | Apply `otel.overlays.json#local-otlp-prometheus`; compose the host (do not start it). |
| Preconditions | none |
| Expected Response | Host builds without exception. |
| Resource Verification | Exactly one `IHostedService` registration whose implementation type is `Microsoft.Health.Fhir.Web.PrometheusMetricsServer`; bound `PrometheusMetricsConfig.Path = /metrics`; matches `selections.local-otlp-prometheus`. |
| Negative Verification | No Azure telemetry registration. |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/expectations/otel/telemetry-selection.expected.json` |

### TC-OTEL-010 Collector outage does not affect requests and causes no Azure fallback — failure

| Field | Value |
|---|---|
| ID | TC-OTEL-010 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-2 `GET /metadata` |
| Description | When the collector answers 503, requests still succeed and telemetry is not redirected to any other exporter. |
| Baseline Status | new-contract |
| Trigger | Apply `otel.overlays.json#local-otlp`; collector substitute serves `otlp-collector.responses.json#unavailable`; start the host; send `requests.json#metadata` 3 times; dispose the host. |
| Preconditions | As TC-OTEL-003. |
| Expected Response | Each request → 200 with a `CapabilityStatement` body; host disposal completes without exception. |
| Resource Verification | Only `otel-collector.baseline.test:4318` received telemetry requests (UNVERIFIED if no OTLP transport seam, as in TC-OTEL-003). |
| Negative Verification | Zero requests to forbidden hosts; no Application Insights/Azure Monitor registration appears. |
| Data References | `testdata/configuration/otel.overlays.json`, `testdata/inputs/http/otlp-collector.responses.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/host/outbound-tripwire.hosts.json` |

## Section TC-KC — Entra ID → Keycloak OIDC sign-in (port 004, tests 005)

Selection: issuer and audience settings only (`FhirServer__Security__Authentication__Authority` = Keycloak realm URL, `…__Audience` = the API client in the realm), with `FhirServer__Security__EnableAadSmartOnFhirProxy=false` on Azure Local. Authentication and authorization stay enabled; claim names (`aud`, `roles`, `oid`, `scope`/`scp`, `fhirUser`) are unchanged (Keycloak protocol mappers emit the same names). HTTP requests come from `testdata/inputs/http/requests.json`; tokens from `testdata/inputs/tokens/tokens.claims.json`; discovery from `testdata/inputs/identity/discovery-behaviors.json`; expected responses from `testdata/expectations/kc/http-responses.expected.json`. Seed: `IFhirDataStore` substitute returns `seed-data/patient-azlocal-001.json` and `-002.json` (version 1). Local cases use `configuration/azlocal.base.env.json`; Azure twins use `configuration/azure.base.env.json`. Allowed hosts: local `keycloak.baseline.test`; Azure `entra.baseline.test`.

### TC-KC-001 Entra reader reads a patient (Azure twin) — happy-path

| Field | Value |
|---|---|
| ID | TC-KC-001 |
| Category | happy-path |
| Entry Point Type | HTTP |
| Entry Point | EP-3 `GET /Patient/{id}` |
| Description | The Azure path accepts an Entra-shaped token with role `globalReader`. |
| Baseline Status | existing-behavior |
| Trigger | Base `azure.base.env.json`; discovery `discovery-behaviors.json#entra`; send `requests.json#read-patient-001` with `<token:entra-reader>`. |
| Preconditions | Seeded patient `azlocal-patient-001`. |
| Expected Response | `responses.patient-001-200`. |
| Resource Verification | Data store substitute received exactly one read for key (`Patient`, `azlocal-patient-001`). |
| Negative Verification | No request to `keycloak.baseline.test`; no request outside the Azure allowed list. |
| Data References | `testdata/configuration/azure.base.env.json`, `testdata/inputs/identity/discovery-behaviors.json`, `testdata/inputs/identity/openid-configuration.entra.json`, `testdata/inputs/tokens/tokens.claims.json`, `testdata/inputs/http/requests.json`, `testdata/seed-data/patient-azlocal-001.json`, `testdata/expectations/kc/http-responses.expected.json` |

### TC-KC-002 Keycloak reader reads a patient — happy-path

| Field | Value |
|---|---|
| ID | TC-KC-002 |
| Category | happy-path |
| Entry Point Type | HTTP |
| Entry Point | EP-3 `GET /Patient/{id}` |
| Description | A Keycloak-issued token (`iss` realm URL, `aud fhir-api`, `roles [globalReader]`) is accepted through realm discovery and JWKS. Azure twin: TC-KC-001. |
| Baseline Status | existing-behavior (configuration only; the JWT bearer setup is authority-based). Task 005 confirms it. |
| Trigger | Base `azlocal.base.env.json`; discovery `#keycloak`; send `requests.json#read-patient-001` with `<token:kc-reader>`. |
| Preconditions | Seeded patient `azlocal-patient-001`. |
| Expected Response | `responses.patient-001-200`. |
| Resource Verification | Discovery substitute received ≥1 request for `/realms/fhir/.well-known/openid-configuration` and ≥1 for `/realms/fhir/protocol/openid-connect/certs`; data store received one read for `azlocal-patient-001`. |
| Negative Verification | Zero requests to forbidden hosts (incl. `entra.baseline.test`, `login.microsoftonline.com`). |
| Data References | `testdata/configuration/azlocal.base.env.json`, `testdata/inputs/identity/discovery-behaviors.json`, `testdata/inputs/identity/openid-configuration.keycloak.json`, `testdata/inputs/tokens/tokens.claims.json`, `testdata/inputs/http/requests.json`, `testdata/seed-data/patient-azlocal-001.json`, `testdata/expectations/kc/http-responses.expected.json` |

### TC-KC-003 No token → 401 with the Keycloak challenge — failure

| Field | Value |
|---|---|
| ID | TC-KC-003 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-3 |
| Description | Unauthenticated read is rejected; the challenge names the Keycloak authority and audience. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | Base `azlocal.base.env.json`; send `requests.json#read-patient-001-anonymous`. |
| Preconditions | Discovery `#keycloak`. |
| Expected Response | `responses.unauthorized-401-keycloak`. |
| Resource Verification | none — rejected before any data access. |
| Negative Verification | Data store substitute received zero calls; zero requests to forbidden hosts. |
| Data References | `testdata/configuration/azlocal.base.env.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/kc/http-responses.expected.json`, `testdata/expectations/http/operationoutcome.unauthorized.json` |

### TC-KC-004 Wrong audience → 401 — failure

| Field | Value |
|---|---|
| ID | TC-KC-004 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-3 |
| Description | A Keycloak token for audience `account` is rejected by the JWT bearer handler. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | As TC-KC-002 with `<token:kc-wrong-audience>`. |
| Preconditions | Discovery `#keycloak`. |
| Expected Response | `responses.unauthorized-401-keycloak`. |
| Resource Verification | none — rejected before any data access. |
| Negative Verification | Data store zero calls; zero requests to forbidden hosts. |
| Data References | `testdata/inputs/tokens/tokens.claims.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/kc/http-responses.expected.json` |

### TC-KC-005 Expired token → 401 — boundary

| Field | Value |
|---|---|
| ID | TC-KC-005 |
| Category | boundary |
| Entry Point Type | HTTP |
| Entry Point | EP-3 |
| Description | A token expired 600 s ago (beyond the default 300 s clock skew) is rejected. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | As TC-KC-002 with `<token:kc-expired>`. |
| Preconditions | Discovery `#keycloak`. |
| Expected Response | `responses.unauthorized-401-keycloak`. |
| Resource Verification | none — rejected before any data access. |
| Negative Verification | Data store zero calls; zero requests to forbidden hosts. |
| Data References | `testdata/inputs/tokens/tokens.claims.json`, `testdata/expectations/kc/http-responses.expected.json` |

### TC-KC-006 Entra-issued token on the Keycloak-configured host → 401 — failure

| Field | Value |
|---|---|
| ID | TC-KC-006 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-3 |
| Description | A token from the Entra-shaped issuer (key not in the Keycloak JWKS) is rejected; the host does not consult Entra. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | As TC-KC-002 with `<token:entra-reader-on-keycloak-host>`. |
| Preconditions | Discovery `#keycloak`. |
| Expected Response | `responses.unauthorized-401-keycloak`. |
| Resource Verification | none — rejected before any data access. |
| Negative Verification | Zero requests to `entra.baseline.test` or any forbidden host; data store zero calls. |
| Data References | `testdata/inputs/tokens/tokens.claims.json`, `testdata/expectations/kc/http-responses.expected.json`, `testdata/expectations/host/outbound-tripwire.hosts.json` |

### TC-KC-007 Token signed by an unpublished key → 401 — failure

| Field | Value |
|---|---|
| ID | TC-KC-007 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-3 |
| Description | A forged `globalAdmin` token whose `kid` is not in the realm JWKS is rejected. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | As TC-KC-002 with `<token:kc-unknown-signing-key>`. |
| Preconditions | Discovery `#keycloak`. |
| Expected Response | `responses.unauthorized-401-keycloak`. |
| Resource Verification | none — rejected before any data access. |
| Negative Verification | Data store zero calls; zero requests to forbidden hosts. |
| Data References | `testdata/inputs/tokens/tokens.claims.json`, `testdata/expectations/kc/http-responses.expected.json` |

### TC-KC-008 Authenticated without roles → 403 — failure

| Field | Value |
|---|---|
| ID | TC-KC-008 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-3 |
| Description | A valid Keycloak token with `roles: []` is authenticated and denied by role-based authorization. Azure twin: same request with `<token:entra-no-roles>` on `azure.base.env.json` → same response. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | As TC-KC-002 with `<token:kc-no-roles>`; twin as described. |
| Preconditions | Discovery `#keycloak` (twin: `#entra`). |
| Expected Response | `responses.forbidden-403` for both runs. |
| Resource Verification | none — denied before any data access. |
| Negative Verification | Data store zero calls; zero requests to forbidden hosts in the local run. |
| Data References | `testdata/inputs/tokens/tokens.claims.json`, `testdata/expectations/kc/http-responses.expected.json`, `testdata/expectations/http/operationoutcome.forbidden.json` |

### TC-KC-009 Single-string `roles` claim is accepted — special-input

| Field | Value |
|---|---|
| ID | TC-KC-009 |
| Category | special-input |
| Entry Point Type | HTTP |
| Entry Point | EP-3 |
| Description | Keycloak mappers emit `roles` as a string when the user has one role; the host treats it like a one-element array. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | As TC-KC-002 with `<token:kc-reader-single-role-string>`. |
| Preconditions | Seeded patient `azlocal-patient-001`. |
| Expected Response | `responses.patient-001-200`. |
| Resource Verification | Data store received one read for `azlocal-patient-001`. |
| Negative Verification | Zero requests to forbidden hosts. |
| Data References | `testdata/inputs/tokens/tokens.claims.json`, `testdata/seed-data/patient-azlocal-001.json`, `testdata/expectations/kc/http-responses.expected.json` |

### TC-KC-010 SMART configuration advertises Keycloak endpoints — happy-path

| Field | Value |
|---|---|
| ID | TC-KC-010 |
| Category | happy-path |
| Entry Point Type | HTTP |
| Entry Point | EP-4 `GET /.well-known/smart-configuration` |
| Description | With the proxy disabled, SMART clients are sent to the Keycloak realm endpoints from discovery. Azure twin: TC-KC-011. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | Base `azlocal.base.env.json`; discovery `#keycloak`; send `requests.json#smart-configuration` (anonymous). |
| Preconditions | none |
| Expected Response | `testdata/expectations/kc/smart-configuration.expected.json#keycloak-proxy-disabled`. |
| Resource Verification | none — read-only, no data store access. |
| Negative Verification | Body contains no `AadSmartOnFhirProxy`, no `/oauth2/v2.0/` and no `login.microsoftonline.com`; zero requests to forbidden hosts. |
| Data References | `testdata/configuration/azlocal.base.env.json`, `testdata/inputs/identity/discovery-behaviors.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/kc/smart-configuration.expected.json` |

### TC-KC-011 SMART configuration on Azure keeps the AAD proxy (Azure twin) — happy-path

| Field | Value |
|---|---|
| ID | TC-KC-011 |
| Category | happy-path |
| Entry Point Type | HTTP |
| Entry Point | EP-4 |
| Description | With `EnableAadSmartOnFhirProxy=true` on the Entra authority, authorize/token endpoints point to the host's proxy and issuer/JWKS come from discovery. |
| Baseline Status | existing-behavior |
| Trigger | Base `azure.base.env.json`; discovery `#entra`; send `requests.json#smart-configuration`. |
| Preconditions | none |
| Expected Response | `smart-configuration.expected.json#entra-proxy-enabled`. |
| Resource Verification | none — read-only. |
| Negative Verification | Zero requests to `keycloak.baseline.test`. |
| Data References | `testdata/configuration/azure.base.env.json`, `testdata/inputs/identity/discovery-behaviors.json`, `testdata/expectations/kc/smart-configuration.expected.json` |

### TC-KC-012 Multi-audience token reads a Unicode patient — special-input

| Field | Value |
|---|---|
| ID | TC-KC-012 |
| Category | special-input |
| Entry Point Type | HTTP |
| Entry Point | EP-3 |
| Description | Keycloak tokens often carry `aud: ["account", "fhir-api"]`; the host accepts them and returns the Unicode-named patient unchanged. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | As TC-KC-002 but `requests.json#read-patient-002` with `<token:kc-reader-multi-audience>`. |
| Preconditions | Seeded patient `azlocal-patient-002`. |
| Expected Response | `responses.patient-002-200`. |
| Resource Verification | Data store received one read for `azlocal-patient-002`. |
| Negative Verification | Zero requests to forbidden hosts. |
| Data References | `testdata/inputs/tokens/tokens.claims.json`, `testdata/seed-data/patient-azlocal-002.json`, `testdata/expectations/kc/http-responses.expected.json` |

### TC-KC-013 Keycloak discovery outage does not advertise Entra URLs — failure

| Field | Value |
|---|---|
| ID | TC-KC-013 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-4 |
| Description | When the configured authority is not an Entra ID authority and discovery fails, the host must not fall back to the Entra URL pattern (`OidcDiscoveryService` fallback). |
| Baseline Status | new-contract — baseline observed (source): after the retry policy, `OidcDiscoveryService` returns `<authority>/oauth2/v2.0/authorize`, `/oauth2/v2.0/token`, issuer `<authority>/v2.0`, JWKS `<authority>/discovery/v2.0/keys`, and the endpoint returns 200 with those URLs. |
| Trigger | Base `azlocal.base.env.json`; discovery `#keycloak-unavailable`; send `requests.json#smart-configuration`. |
| Preconditions | none |
| Expected Response | Status in the inclusive range 500–599; `Content-Type` media type `application/fhir+json` or `application/json`; body is an `OperationOutcome` with ≥1 issue of severity `error`. |
| Resource Verification | Discovery substitute received ≥1 request for `/realms/fhir/.well-known/openid-configuration`. |
| Negative Verification | Body and headers contain no `/oauth2/v2.0/` and no `/discovery/v2.0/keys`; zero requests to forbidden hosts. Azure twin (Entra authority, discovery 503): the Entra fallback stays as at the snapshot (200 with the Entra-pattern URLs). |
| Data References | `testdata/inputs/identity/discovery-behaviors.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/host/outbound-tripwire.hosts.json` |

### TC-KC-014 AAD SMART proxy is closed on Azure Local — failure

| Field | Value |
|---|---|
| ID | TC-KC-014 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-5 `GET /AadSmartOnFhirProxy/authorize` |
| Description | With the proxy disabled, the Entra-specific proxy answers 401 and makes no discovery call. |
| Baseline Status | existing-behavior (configuration only) |
| Trigger | Base `azlocal.base.env.json`; send `requests.json#aad-proxy-authorize` (anonymous). |
| Preconditions | Discovery `#keycloak`. |
| Expected Response | `responses.aad-proxy-disabled-401` (status 401). |
| Resource Verification | none — no state change. |
| Negative Verification | No `Location` header; zero requests from the proxy controller to any host (the discovery substitute's request count does not increase during the request); zero requests to forbidden hosts. |
| Data References | `testdata/inputs/http/requests.json`, `testdata/expectations/kc/http-responses.expected.json` |

## Section TC-MI — Managed identity → Keycloak service account or native credentials (port 006, tests 007)

Selection (new-contract, `config-contract.md`, skill `azure-managed-identity-to-keycloak`): all three of `IDENTITY_TOKEN_FILE`, `IDENTITY_CLIENT_ID`, `IDENTITY_TOKEN_ENDPOINT` present → the application's own service credential (`IAccessTokenProvider` and `Azure.Core.TokenCredential` from DI) obtains tokens from the Keycloak token endpoint with the projected service-account token as client assertion; one or two of them present → startup fails naming each missing one; none present → no Azure Local service credential (Azure default registrations stay, and on Azure Local nothing may resolve them). SQL, S3 and secrets use native credentials (TC-SQL, TC-S3, Key Vault port); Keycloak tokens are never sent to them. The full use-site inventory is `testdata/expectations/mi/credential-inventory.json`. Allowed host: `keycloak.baseline.test`. Downstream resource URI used for acquisition: `https://fhir-downstream.baseline.test`.

### TC-MI-001 Azure registrations stay managed identity (Azure twin) — happy-path

| Field | Value |
|---|---|
| ID | TC-MI-001 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | On the Azure base, `IAccessTokenProvider` resolves to `AzureAccessTokenProvider` (system-assigned managed identity) and `TokenCredential` to `DefaultAzureCredential`, as today. |
| Baseline Status | existing-behavior |
| Trigger | Apply `mi.overlays.json#azure-default`; compose the host; resolve both services from a scope. |
| Preconditions | No `IDENTITY_*`, `AZURE_*`, `MSI_*` variables (base `unset`). |
| Expected Response | Resolution succeeds; types are `Microsoft.Health.Fhir.Core.Features.Operations.AzureAccessTokenProvider` and `Azure.Identity.DefaultAzureCredential`. |
| Resource Verification | `AzureAccessTokenProvider.TokenCredential` is an `Azure.Identity.ManagedIdentityCredential`. |
| Negative Verification | No token is requested (no `GetToken*` call); zero outbound requests (construction only). |
| Data References | `testdata/configuration/mi.overlays.json`, `testdata/configuration/azure.base.env.json`, `testdata/expectations/mi/credential-inventory.json` |

### TC-MI-002 Keycloak service-account token on Azure Local — happy-path

| Field | Value |
|---|---|
| ID | TC-MI-002 |
| Category | happy-path |
| Entry Point Type | Public method |
| Entry Point | EP-7 `IAccessTokenProvider.GetAccessTokenForResourceAsync(new Uri("https://fhir-downstream.baseline.test"), ct)` |
| Description | The local credential exchanges the mounted service-account token at `IDENTITY_TOKEN_ENDPOINT` and returns the issued access token. Azure twin: TC-MI-001. |
| Baseline Status | new-contract — baseline: see `token-request.expected.json#baselineObserved`. |
| Trigger | Apply `mi.overlays.json#local-identity` (temp file per `mounted-files.json#sa-token`); compose the host; resolve `IAccessTokenProvider`; call the method once. |
| Preconditions | Token endpoint substitute serves `token-endpoint.responses.json#success`. |
| Expected Response | Returns the substituted `access_token` value exactly. |
| Resource Verification | Exactly one request to the token endpoint matching `token-request.expected.json#request` (`client_assertion` = file content). |
| Negative Verification | Zero requests to `169.254.169.254` or any forbidden host; no `Azure.Identity` credential constructed (seam, else UNVERIFIED per R4); token, assertion and client id not in logs. |
| Data References | `testdata/configuration/mi.overlays.json`, `testdata/inputs/credentials/mounted-files.json`, `testdata/inputs/credentials/token-endpoint.responses.json`, `testdata/expectations/mi/token-request.expected.json`, `testdata/expectations/host/outbound-tripwire.hosts.json` |

### TC-MI-003 Rotated service-account token is read again — boundary

| Field | Value |
|---|---|
| ID | TC-MI-003 |
| Category | boundary |
| Entry Point Type | Public method |
| Entry Point | EP-7 |
| Description | The token file is re-read when a new access token is needed, so Kubernetes token rotation needs no restart. |
| Baseline Status | new-contract |
| Trigger | As TC-MI-002, but the substitute serves `#success-lowercase-type-short-lived` (`expires_in: 1`); call once; overwrite the file with `{{RANDOM:SA_TOKEN_ROTATED}}`; wait 2 s; call again. |
| Preconditions | As TC-MI-002. |
| Expected Response | Both calls return the substituted `access_token`. |
| Resource Verification | Exactly two token-endpoint requests; the first `client_assertion` equals the original content, the second equals the rotated content. |
| Negative Verification | No request reuses the old assertion after rotation; zero requests to forbidden hosts. |
| Data References | `testdata/configuration/mi.overlays.json`, `testdata/inputs/credentials/mounted-files.json`, `testdata/inputs/credentials/token-endpoint.responses.json`, `testdata/expectations/mi/token-request.expected.json` |

### TC-MI-004 Partial identity settings fail at startup — failure

| Field | Value |
|---|---|
| ID | TC-MI-004 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | Theory rows `local-identity-missing-endpoint`, `local-identity-missing-client-id`: startup fails naming the missing variable, never its value, with no managed-identity fallback. |
| Baseline Status | new-contract — baseline: variables ignored, host composes. |
| Trigger | Apply the row's overlay from `mi.overlays.json`; compose the host. |
| Preconditions | Temp token file exists. |
| Expected Response | As `failures.expected.json#startupFailures.<row>`. |
| Resource Verification | none — startup stops. |
| Negative Verification | Zero outbound requests; no `Azure.Identity` credential constructed (seam, else UNVERIFIED). |
| Data References | `testdata/configuration/mi.overlays.json`, `testdata/expectations/mi/failures.expected.json` |

### TC-MI-005 Azure Local host without workload identity constructs no Azure credential — boundary

| Field | Value |
|---|---|
| ID | TC-MI-005 |
| Category | boundary |
| Entry Point Type | Process startup |
| Entry Point | EP-1 plus EP-3 (`GET /Patient/{id}` with `<token:kc-reader>`) |
| Description | With no `IDENTITY_*` and the disabled-feature settings, composing the host and serving an authenticated read creates no managed identity / default credential and calls no identity endpoint. |
| Baseline Status | new-contract for the construction count (needs a seam); existing-behavior for "no IMDS request" by source reading (Cosmos, ACR, embeddings and Blob MI paths are not reached with this configuration). |
| Trigger | Apply `mi.overlays.json#local-no-identity`; start the host; send `requests.json#read-patient-001` with `<token:kc-reader>`. |
| Preconditions | Discovery `#keycloak`; seeded patient 001. |
| Expected Response | `responses.patient-001-200`. |
| Resource Verification | Credential construction count = 0 (seam, else UNVERIFIED). |
| Negative Verification | Zero requests to `169.254.169.254`, `login.microsoftonline.com` and every forbidden host. |
| Data References | `testdata/configuration/mi.overlays.json`, `testdata/inputs/tokens/tokens.claims.json`, `testdata/expectations/kc/http-responses.expected.json`, `testdata/expectations/host/outbound-tripwire.hosts.json` |

### TC-MI-006 Missing token file fails acquisition without fallback — failure

| Field | Value |
|---|---|
| ID | TC-MI-006 |
| Category | failure |
| Entry Point Type | Public method |
| Entry Point | EP-7 |
| Description | If the mounted token file does not exist, acquisition fails naming `IDENTITY_TOKEN_FILE` (not the path) and makes no request. |
| Baseline Status | new-contract |
| Trigger | Apply `mi.overlays.json#local-identity-token-file-absent`; compose the host; call as TC-MI-002. |
| Preconditions | Path not created (`mounted-files.json#sa-token-missing`). |
| Expected Response | Throws as `failures.expected.json#acquisitionFailures.local-identity-token-file-absent`. |
| Resource Verification | Token endpoint request count = 0. |
| Negative Verification | Zero requests to IMDS or forbidden hosts; no `Azure.Identity` credential constructed. |
| Data References | `testdata/configuration/mi.overlays.json`, `testdata/inputs/credentials/mounted-files.json`, `testdata/expectations/mi/failures.expected.json` |

### TC-MI-007 Rejected client fails without fallback or disclosure — failure

| Field | Value |
|---|---|
| ID | TC-MI-007 |
| Category | failure |
| Entry Point Type | Public method |
| Entry Point | EP-7 |
| Description | A 401 `invalid_client` from Keycloak surfaces as a failure; no other credential is tried. |
| Baseline Status | new-contract |
| Trigger | As TC-MI-002 with `token-endpoint.responses.json#invalid-client`. |
| Preconditions | As TC-MI-002. |
| Expected Response | Throws as `acquisitionFailures.invalid-client`. |
| Resource Verification | Exactly one token-endpoint request. |
| Negative Verification | Zero IMDS/forbidden requests; assertion content not in logs or exception chain. |
| Data References | `testdata/inputs/credentials/token-endpoint.responses.json`, `testdata/expectations/mi/failures.expected.json` |

### TC-MI-008 DI `TokenCredential` is the Keycloak credential — special-input

| Field | Value |
|---|---|
| ID | TC-MI-008 |
| Category | special-input |
| Entry Point Type | Public method |
| Entry Point | EP-7 `TokenCredential.GetTokenAsync(new TokenRequestContext(new[] { "https://fhir-downstream.baseline.test/.default" }), ct)` |
| Description | The DI `TokenCredential` used by SDK-style consumers is the local credential; a lower-case `token_type` and extra response fields are accepted; `ExpiresOn` reflects `expires_in`. |
| Baseline Status | new-contract — baseline resolves `DefaultAzureCredential`. |
| Trigger | Apply `#local-identity`; substitute serves `#success-lowercase-type-short-lived`; resolve `TokenCredential`; call once. |
| Preconditions | As TC-MI-002. |
| Expected Response | `AccessToken.Token` equals the substituted value; `ExpiresOn` is within [request time, request time + 5 s]. |
| Resource Verification | One token-endpoint request matching `token-request.expected.json#request`. |
| Negative Verification | Resolved type's assembly is not `Azure.Identity`; zero forbidden requests. |
| Data References | `testdata/inputs/credentials/token-endpoint.responses.json`, `testdata/expectations/mi/token-request.expected.json` |

### TC-MI-009 Every managed-identity use site is replaced or unreachable — happy-path

| Field | Value |
|---|---|
| ID | TC-MI-009 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | For each inventory item with a `diService`, resolving that service from the composed Azure Local host gives the `azureLocalResolution`. Items owned by 006 (MI-USE-02, 03) and the disabled items (06, 07) are asserted by task 007; items owned by 008 (04, 05) by tasks 009 and 013. |
| Baseline Status | new-contract — baseline: all items resolve to their Azure implementation (inventory `azureCredential`). |
| Trigger | Apply `mi.overlays.json#local-identity` (007) or `host.overlays.json#local-hosting` (013); compose the host; resolve each `diService` in a scope. |
| Preconditions | As the overlay requires. |
| Expected Response | Each resolution succeeds with the expected type, or returns null where the expectation is "not registered". |
| Resource Verification | Per-item results equal `credential-inventory.json#items[*].azureLocalResolution`. |
| Negative Verification | No resolved instance is or holds an `Azure.Identity` credential; zero outbound requests. |
| Data References | `testdata/expectations/mi/credential-inventory.json`, `testdata/configuration/mi.overlays.json`, `testdata/configuration/host.overlays.json` |

### TC-MI-010 Token endpoint outage fails without fallback — failure

| Field | Value |
|---|---|
| ID | TC-MI-010 |
| Category | failure |
| Entry Point Type | Public method |
| Entry Point | EP-7 |
| Description | A 503 from the token endpoint fails acquisition; no managed identity or other endpoint is tried. |
| Baseline Status | new-contract |
| Trigger | As TC-MI-002 with `token-endpoint.responses.json#unavailable`. |
| Preconditions | As TC-MI-002. |
| Expected Response | Throws as `acquisitionFailures.unavailable`. |
| Resource Verification | ≥1 token-endpoint request; all requests go to `keycloak.baseline.test`. |
| Negative Verification | Zero IMDS/forbidden requests. |
| Data References | `testdata/inputs/credentials/token-endpoint.responses.json`, `testdata/expectations/mi/failures.expected.json` |

## Section TC-S3 — Azure Blob Storage → SeaweedFS over the S3 API (port 008, tests 009)

Selection (new-contract, `config-contract.md`, skill `azure-blob-storage-to-seaweedfs-s3`): presence of `CONNECTION_STORAGE_ENDPOINT` (Radius connection `storage`) selects the S3 implementation of `IExportDestinationClient`, `IIntegrationDataStoreClient` and the Blob part of the anonymization `IArtifactProvider`; it also requires `CONNECTION_STORAGE_CONTAINERNAME`, `CONNECTION_STORAGE_ACCESSKEYID`, `CONNECTION_STORAGE_SECRETACCESSKEY`. Path-style addressing (`https://seaweedfs.baseline.test:8333/<bucket>/<key>`), Signature V4. One bucket per site: an export/import container id becomes a key prefix `<containerId>/`; anonymization configuration lives under `anonymization/`. Without it, today's Azure selection (`StorageAccountUri` → managed identity; otherwise connection string) is unchanged. All S3 traffic goes to the in-memory substitute `testdata/inputs/storage/s3-store.seed.json`; expectations in `testdata/expectations/s3/storage-contract.expected.json`. Services are resolved from the composed host built with `s3.overlays.json#local-s3` unless stated. Allowed host: `seaweedfs.baseline.test:8333`.

### TC-S3-001 Azure storage selection is unchanged (Azure twin) — happy-path

| Field | Value |
|---|---|
| ID | TC-S3-001 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | With `StorageAccountUri` set and no `CONNECTION_STORAGE_*`, the composed host resolves the Azure Blob implementations; with only connection strings it resolves the connection-string initializers. Two rows: `azure-uri`, `azure-connection-string`. |
| Baseline Status | existing-behavior |
| Trigger | Apply `s3.overlays.json#<row>`; compose the host; resolve `IExportDestinationClient`, `IExportClientInitializer<BlobServiceClient>`, `IIntegrationDataStoreClient`, `IIntegrationDataStoreClientInitializer`. |
| Preconditions | The composer must not substitute these four services in this case. |
| Expected Response | `azure-uri`: `AzureExportDestinationClient`, `AzureAccessTokenClientInitializer`, `AzureBlobIntegrationDataStoreClient`, `AzureAccessTokenClientInitializerV2`. `azure-connection-string`: `AzureExportDestinationClient`, `AzureConnectionStringClientInitializer`, `AzureBlobIntegrationDataStoreClient`, `AzureConnectionStringClientInitializerV2`. |
| Resource Verification | none — resolution only; no storage request. |
| Negative Verification | Zero outbound requests; no S3 implementation type resolved. |
| Data References | `testdata/configuration/s3.overlays.json`, `testdata/configuration/azure.base.env.json` |

### TC-S3-002 Export file is written and committed to S3 — happy-path

| Field | Value |
|---|---|
| ID | TC-S3-002 |
| Category | happy-path |
| Entry Point Type | Public method |
| Entry Point | EP-8 `ConnectAsync(ct, "exportbaseline")`, `WriteFilePart("Patient-1.ndjson", line)` ×3, `Commit()` |
| Description | `$export` output lands as one object per file under the container prefix, with the same bytes the Azure writer produces. |
| Baseline Status | new-contract — baseline: `CONNECTION_STORAGE_*` ignored; `AzureExportDestinationClient` with `AzureConnectionStringClientInitializer` is resolved and `ConnectAsync` throws `DestinationConnectionException` (400, "The given connection settings is not in proper format."). |
| Trigger | Inputs from `inputs/storage/export-lines.json`. |
| Preconditions | Empty bucket `fhir.exports`. |
| Expected Response | `Commit()` returns one entry: `Patient-1.ndjson` → `export.commitUri`. |
| Resource Verification | Object `exportbaseline/Patient-1.ndjson` exists; content follows `export.contentRule`; exactly `export.lineCount` lines. Every write request carries a Signature V4 `Authorization` header whose credential starts with the `CONNECTION_STORAGE_ACCESSKEYID` value. |
| Negative Verification | No other object is created; zero requests to forbidden hosts; the secret access key is not in any request URL, header value other than the signature, log or exception. |
| Data References | `testdata/configuration/s3.overlays.json`, `testdata/inputs/storage/export-lines.json`, `testdata/inputs/storage/s3-store.seed.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-003 Large export file is committed intact — boundary

| Field | Value |
|---|---|
| ID | TC-S3-003 |
| Category | boundary |
| Entry Point Type | Public method |
| Entry Point | EP-8 |
| Description | A file above the 8 MiB part size (generator `export-12MiB`) is committed completely, using multipart upload if the implementation needs it. |
| Baseline Status | new-contract |
| Trigger | `ConnectAsync(ct, "exportlarge")`; `WriteFilePart("Observation-1.ndjson", line)` per generator line; `CommitFile("Observation-1.ndjson")`. |
| Preconditions | Empty bucket. |
| Expected Response | Returns `https://seaweedfs.baseline.test:8333/fhir.exports/exportlarge/Observation-1.ndjson`. |
| Resource Verification | Object length equals the recorded bytes written; SHA-256 of the object equals SHA-256 of the written bytes. |
| Negative Verification | No incomplete multipart upload remains in the substitute after commit; zero forbidden requests. |
| Data References | `testdata/inputs/storage/s3-store.seed.json` |

### TC-S3-004 Special characters in export file names — special-input

| Field | Value |
|---|---|
| ID | TC-S3-004 |
| Category | special-input |
| Entry Point Type | Public method |
| Entry Point | EP-8 |
| Description | File name `Patient ü+#1.ndjson` maps to key `exportbaseline/Patient ü+#1.ndjson` and a correctly percent-encoded URI. |
| Baseline Status | new-contract |
| Trigger | `ConnectAsync(ct, "exportbaseline")`; write line 1 of `export-lines.json` to that name; `Commit()`. |
| Preconditions | Empty bucket. |
| Expected Response | One entry whose URI's `AbsolutePath`, after `Uri.UnescapeDataString`, equals `/fhir.exports/exportbaseline/Patient ü+#1.ndjson`. |
| Resource Verification | The substitute holds exactly that key with the line plus `Environment.NewLine`. |
| Negative Verification | No key `exportbaseline/Patient ` (truncated at `#`) or with literal `%` sequences exists. |
| Data References | `testdata/inputs/storage/export-lines.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-005 Access denied on write maps to 403 — failure

| Field | Value |
|---|---|
| ID | TC-S3-005 |
| Category | failure |
| Entry Point Type | Public method |
| Entry Point | EP-8 |
| Description | An S3 `AccessDenied` on upload surfaces as `DestinationConnectionException` 403, as Azure credential failures do. |
| Baseline Status | new-contract |
| Trigger | `ConnectAsync(ct, "exportfail")`; `WriteFilePart("Patient-1.ndjson", line 1)`; `Commit()`. Substitute behavior `failureBehaviors.put-access-denied`. |
| Preconditions | Empty bucket. |
| Expected Response | The first of `WriteFilePart`/`Commit` that sends a PUT/POST throws `export.accessDenied`. |
| Resource Verification | No object under `exportfail/` exists. |
| Negative Verification | No retry against any other host; secret not in message/logs. |
| Data References | `testdata/inputs/storage/s3-store.seed.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-006 Unreachable store and unconnected client — failure

| Field | Value |
|---|---|
| ID | TC-S3-006 |
| Category | failure |
| Entry Point Type | Public method |
| Entry Point | EP-8 |
| Description | Row `unreachable`: transport exception during `ConnectAsync` → `export.unreachable`. Row `not-connected`: `WriteFilePart` before `ConnectAsync` → `export.notConnected` (same message as the Azure client). |
| Baseline Status | new-contract (the `not-connected` message is existing-behavior of `AzureExportDestinationClient`) |
| Trigger | Row `unreachable`: substitute `failureBehaviors.endpoint-unreachable`; `ConnectAsync(ct, "exportbaseline")`. Row `not-connected`: new resolved client; `WriteFilePart("Patient-1.ndjson", line 1)`. |
| Preconditions | none |
| Expected Response | As the row's expectation. |
| Resource Verification | none — nothing written. |
| Negative Verification | Zero requests to forbidden hosts (no Azure fallback). |
| Data References | `testdata/inputs/storage/s3-store.seed.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-007 Import source properties — happy-path

| Field | Value |
|---|---|
| ID | TC-S3-007 |
| Category | happy-path |
| Entry Point Type | Public method |
| Entry Point | EP-9 `GetPropertiesAsync(new Uri("https://seaweedfs.baseline.test:8333/fhir.exports/import/patients.ndjson"), ct)` |
| Description | Returns exactly the keys `ETag` (string, quoted, as stored) and `Length` (long), which `ImportOrchestratorJob` compares and sums. |
| Baseline Status | new-contract (key names and types are existing-behavior of `AzureBlobIntegrationDataStoreClient`) |
| Trigger | Call once. |
| Preconditions | Seed objects loaded. |
| Expected Response | Dictionary equal to `import.properties["import/patients.ndjson"]` with types `import.etagType`/`import.lengthType`. |
| Resource Verification | One HEAD (or equivalent metadata) request for that key. |
| Negative Verification | No GET of the object body; zero forbidden requests. |
| Data References | `testdata/inputs/storage/s3-store.seed.json`, `testdata/seed-data/import/patients.ndjson`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-008 Import source download — happy-path

| Field | Value |
|---|---|
| ID | TC-S3-008 |
| Category | happy-path |
| Entry Point Type | Public method |
| Entry Point | EP-9 `DownloadResource(uri, 0, ct)` |
| Description | Reading the returned stream to the end yields the seed NDJSON byte for byte, using ranged reads. |
| Baseline Status | new-contract |
| Trigger | URI of `import/patients.ndjson`; read the stream to the end. |
| Preconditions | Seed objects loaded. |
| Expected Response | Bytes equal `seed-data/import/patients.ndjson` (3 lines). |
| Resource Verification | Every GET for the object has a `Range` header (`import.rangedRead`). |
| Negative Verification | Zero forbidden requests. |
| Data References | `testdata/seed-data/import/patients.ndjson`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-009 Download from an offset and across ranges — boundary

| Field | Value |
|---|---|
| ID | TC-S3-009 |
| Category | boundary |
| Entry Point Type | Public method |
| Entry Point | EP-9 `DownloadResource(uri, startOffset, ct)` |
| Description | Row `offset`: `startOffset` = byte length of line 1 + 1 (its `\n`) of `patients.ndjson` → stream starts at line 2. Row `large`: `import/large-20MiB.ndjson` from 0 → 20,971,520 bytes. |
| Baseline Status | new-contract |
| Trigger | Read each stream to the end. |
| Preconditions | Seed objects loaded (large object generated). |
| Expected Response | Row `offset`: bytes equal lines 2–3 of the seed file. Row `large`: length 20,971,520 and SHA-256 equal to the generator output. |
| Resource Verification | Every GET has a `Range` header; no range is longer than 8,388,608 bytes; the union of requested ranges covers [startOffset, length−1] with no gap. |
| Negative Verification | No GET without `Range`; zero forbidden requests. |
| Data References | `testdata/inputs/storage/s3-store.seed.json`, `testdata/seed-data/import/patients.ndjson`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-010 Empty import object — boundary

| Field | Value |
|---|---|
| ID | TC-S3-010 |
| Category | boundary |
| Entry Point Type | Public method |
| Entry Point | EP-9 `GetPropertiesAsync` and `DownloadResource(uri, 0, ct)` |
| Description | A zero-byte object reports `Length` 0 and yields an empty stream. |
| Baseline Status | new-contract |
| Trigger | URI of `import/empty.ndjson`. |
| Preconditions | Seed objects loaded. |
| Expected Response | Properties equal `import.properties["import/empty.ndjson"]`; the stream's first `Read` returns 0. |
| Resource Verification | none — read-only. |
| Negative Verification | No exception; zero forbidden requests. |
| Data References | `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-011 Special characters in import keys — special-input

| Field | Value |
|---|---|
| ID | TC-S3-011 |
| Category | special-input |
| Entry Point Type | Public method |
| Entry Point | EP-9 `GetPropertiesAsync`, `DownloadResource` |
| Description | Key `import/patients ü 2026+#1.ndjson`, given as a percent-encoded URI, resolves to that exact key. |
| Baseline Status | new-contract |
| Trigger | URI `https://seaweedfs.baseline.test:8333/fhir.exports/import/patients%20%C3%BC%202026%2B%231.ndjson`. |
| Preconditions | Seed objects loaded. |
| Expected Response | `Length` and bytes equal `seed-data/import/patients.ndjson`. |
| Resource Verification | The substitute resolved the request to the exact key above. |
| Negative Verification | No request for a key containing a literal `%`; zero forbidden requests. |
| Data References | `testdata/inputs/storage/s3-store.seed.json`, `testdata/seed-data/import/patients.ndjson` |

### TC-S3-012 Missing object and foreign host — failure

| Field | Value |
|---|---|
| ID | TC-S3-012 |
| Category | failure |
| Entry Point Type | Public method |
| Entry Point | EP-9 `GetPropertiesAsync` |
| Description | Row `missing`: `import/missing.ndjson` → `import.missing` (404). Row `foreign-host`: `https://baselinestorage.blob.core.windows.net/fhir/import/patients.ndjson` → `import.foreignHost` (400) without contacting that host. |
| Baseline Status | new-contract |
| Trigger | Call once per row. |
| Preconditions | Seed objects loaded. |
| Expected Response | As the row's expectation. |
| Resource Verification | Row `missing`: one request to the substitute. Row `foreign-host`: zero requests. |
| Negative Verification | Zero requests to `baselinestorage.blob.core.windows.net` or any forbidden host. |
| Data References | `testdata/inputs/storage/s3-store.seed.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-013 Anonymization configuration from S3 — happy-path

| Field | Value |
|---|---|
| ID | TC-S3-013 |
| Category | happy-path |
| Entry Point Type | Public method |
| Entry Point | EP-10 `IArtifactProvider.FetchAsync(record, target, ct)` |
| Description | Rows `no-etag` and `matching-etag` (quoted MD5 of the object): the configuration bytes are copied to the target stream. |
| Baseline Status | new-contract (behavior and messages are existing-behavior of `AnonymizationConfigurationArtifactProvider` on Blob) |
| Trigger | `ExportJobRecord` with `AnonymizationConfigurationLocation = "anonymization-config.json"`, `AnonymizationConfigurationCollectionReference = null`, `AnonymizationConfigurationFileETag` per row. |
| Preconditions | Seed objects loaded. |
| Expected Response | Completes; target bytes equal `inputs/storage/anonymization-config.json`. |
| Resource Verification | Row `matching-etag`: the GET carried `If-Match` with that ETag. |
| Negative Verification | No container-registry request (ACR disabled); zero forbidden requests. |
| Data References | `testdata/inputs/storage/anonymization-config.json`, `testdata/inputs/storage/s3-store.seed.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-014 Anonymization ETag mismatch — failure

| Field | Value |
|---|---|
| ID | TC-S3-014 |
| Category | failure |
| Entry Point Type | Public method |
| Entry Point | EP-10 |
| Description | A stale ETag (`"00000000000000000000000000000000"`) makes the fetch fail as on Blob. |
| Baseline Status | new-contract |
| Trigger | As TC-S3-013 with that ETag; substitute `failureBehaviors.precondition-failed`. |
| Preconditions | Seed objects loaded. |
| Expected Response | Throws `anonymization.etagMismatch`. |
| Resource Verification | Target stream length 0. |
| Negative Verification | Zero forbidden requests. |
| Data References | `testdata/inputs/storage/s3-store.seed.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-015 Anonymization configuration missing or too large — boundary

| Field | Value |
|---|---|
| ID | TC-S3-015 |
| Category | boundary |
| Entry Point Type | Public method |
| Entry Point | EP-10 |
| Description | Row `missing`: `missing-config.json` → `anonymization.notFound`. Row `too-large`: `too-large.json` (1,048,577 bytes, one byte over 1 MB) → `anonymization.tooLarge`. |
| Baseline Status | new-contract (messages are existing-behavior) |
| Trigger | As TC-S3-013 with the row's location and no ETag. |
| Preconditions | Seed objects loaded. |
| Expected Response | As the row's expectation (exact message). |
| Resource Verification | Target stream length 0 in both rows. |
| Negative Verification | Row `too-large`: no full-body GET of the object (size checked from metadata first); zero forbidden requests. |
| Data References | `testdata/inputs/storage/s3-store.seed.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-016 Incomplete S3 connection values fail at startup — failure

| Field | Value |
|---|---|
| ID | TC-S3-016 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | Rows `local-s3-missing-secret`, `local-s3-missing-container`: startup fails naming the missing variable. |
| Baseline Status | new-contract — baseline: variables ignored, host composes. |
| Trigger | Apply the row's overlay; compose the host. |
| Preconditions | none |
| Expected Response | As `startupFailures.<row>`. |
| Resource Verification | none — startup stops. |
| Negative Verification | Zero outbound requests; no Azure Blob client constructed. |
| Data References | `testdata/configuration/s3.overlays.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-017 S3 and Azure storage both configured — failure

| Field | Value |
|---|---|
| ID | TC-S3-017 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | Ambiguous configuration (S3 connection plus Azure `StorageAccountUri`) fails instead of silently choosing one. |
| Baseline Status | new-contract — baseline: Azure managed-identity export initializer selected. |
| Trigger | Apply `s3.overlays.json#local-s3-with-azure-storage`; compose the host. |
| Preconditions | none |
| Expected Response | As `startupFailures.local-s3-with-azure-storage`. |
| Resource Verification | none — startup stops. |
| Negative Verification | Zero outbound requests; no managed-identity credential constructed. |
| Data References | `testdata/configuration/s3.overlays.json`, `testdata/expectations/s3/storage-contract.expected.json` |

### TC-S3-018 Import error file: prepare, upload, commit, append, lease — happy-path

| Field | Value |
|---|---|
| ID | TC-S3-018 |
| Category | happy-path |
| Entry Point Type | Public method |
| Entry Point | EP-9 `PrepareResourceAsync`, `UploadBlockAsync`, `CommitAsync`, `AppendCommitAsync`, `TryAcquireLeaseAsync`, `TryReleaseLeaseAsync` |
| Description | The sequence `ImportErrorStore` uses works on S3: prepare `importerrors`/`err-1.ndjson`; upload blocks `b1` = "A\n", `b2` = "B\n"; `CommitAsync([b1, b2])`; upload `b3` = "C\n"; `AppendCommitAsync([b3])`; acquire then release a lease on the object. |
| Baseline Status | new-contract |
| Trigger | Call in the order above with block ids base64 of `"0001"`, `"0002"`, `"0003"`. |
| Preconditions | Empty bucket. |
| Expected Response | `PrepareResourceAsync` returns `https://seaweedfs.baseline.test:8333/fhir.exports/importerrors/err-1.ndjson`; `TryAcquireLeaseAsync` returns a non-empty string; other calls complete. |
| Resource Verification | After `CommitAsync` the object `importerrors/err-1.ndjson` is exactly `A\nB\n`; after `AppendCommitAsync` exactly `A\nB\nC\n`. |
| Negative Verification | No other key remains (staged blocks are not visible objects after commit); zero forbidden requests. |
| Data References | `testdata/inputs/storage/s3-store.seed.json` |

## Section TC-SQL — Azure SQL + Entra/MI → SQL Server container with SQL login (port 010, tests 011)

Selection (new-contract, `config-contract.md`, skill `azure-sql-to-sql-server-container`): presence of `CONNECTION_SQL_HOST` (Radius connection `sql`) makes the host build `SqlServer:ConnectionString` from `CONNECTION_SQL_HOST`, `_PORT`, `_DATABASE`, `_TLS` and the application login `SQL_USERNAME`/`SQL_PASSWORD` (Kubernetes Secret), with `Encrypt=Mandatory`, `TrustServerCertificate=false`, no `Authentication` keyword and no access token. `CONNECTION_SQL_TLS` must be `required` (rulebook: encrypted transport). Without `CONNECTION_SQL_HOST`, `SqlServer:ConnectionString` is used exactly as today, including the Key Vault port's Kubernetes Secret delivery. In this section the SQL boundary is **not** substituted at `ISqlConnectionBuilder`: the production `DefaultSqlConnectionBuilder` is resolved and its connection is never opened; the data store, schema initializer and SQL hosted services stay substituted/not started. Expectations: `testdata/expectations/sql/connection.expected.json`. Allowed hosts: none.

### TC-SQL-001 Azure managed-identity connection string is unchanged (Azure twin) — happy-path

| Field | Value |
|---|---|
| ID | TC-SQL-001 |
| Category | happy-path |
| Entry Point Type | Public method |
| Entry Point | EP-11 `ISqlConnectionBuilder.GetSqlConnection()` |
| Description | The template-shaped Azure SQL connection (Authentication=ActiveDirectoryMSI) reaches SqlClient unchanged. |
| Baseline Status | existing-behavior (probe P-SQL) |
| Trigger | Apply `sql.overlays.json#azure-msi`; compose the host; resolve `ISqlConnectionBuilder`; call `GetSqlConnection()`; parse `ConnectionString`. |
| Preconditions | none |
| Expected Response | A closed `SqlConnection`. |
| Resource Verification | Parsed properties equal `azure-msi.effective`; bound `SqlServerDataStoreConfiguration.AuthenticationType` equals `azure-msi.options`. |
| Negative Verification | Connection state `Closed`; zero outbound requests (no token acquired). |
| Data References | `testdata/configuration/sql.overlays.json`, `testdata/configuration/azure.base.env.json`, `testdata/expectations/sql/connection.expected.json` |

### TC-SQL-002 SQL-login connection string from a Kubernetes Secret is unchanged — happy-path

| Field | Value |
|---|---|
| ID | TC-SQL-002 |
| Category | happy-path |
| Entry Point Type | Public method |
| Entry Point | EP-11 |
| Description | The Key Vault port's local shape (`SqlServer__ConnectionString` with User ID/Password) keeps working with no added validation. |
| Baseline Status | existing-behavior (probe P-SQL) |
| Trigger | Apply `sql.overlays.json#local-connection-string-sql-login`; as TC-SQL-001. |
| Preconditions | none |
| Expected Response | A closed `SqlConnection`. |
| Resource Verification | Parsed properties equal `local-connection-string-sql-login.effective`. |
| Negative Verification | `SqlConnection.AccessToken` is null; zero outbound requests; password not logged. |
| Data References | `testdata/configuration/sql.overlays.json`, `testdata/expectations/sql/connection.expected.json` |

### TC-SQL-003 Connection built from Radius values and the app login — happy-path

| Field | Value |
|---|---|
| ID | TC-SQL-003 |
| Category | happy-path |
| Entry Point Type | Public method |
| Entry Point | EP-11 |
| Description | With `CONNECTION_SQL_*` and `SQL_*`, the effective connection uses the app login over verified TLS, not `sa`, not Entra. Azure twin: TC-SQL-001. |
| Baseline Status | new-contract — baseline: see `local-parts.baselineObserved`. |
| Trigger | Apply `sql.overlays.json#local-parts`; compose the host; as TC-SQL-001. |
| Preconditions | Temp `SSL_CERT_FILE` exists. |
| Expected Response | A closed `SqlConnection`. |
| Resource Verification | Parsed properties equal `local-parts.effective`; options equal `local-parts.options`. |
| Negative Verification | Everything in `local-parts.mustNotBeSet` holds; `UserID` ≠ `sa`; zero outbound requests (no IMDS, no Entra); password not in logs. |
| Data References | `testdata/configuration/sql.overlays.json`, `testdata/inputs/credentials/mounted-files.json`, `testdata/expectations/sql/connection.expected.json` |

### TC-SQL-004 Missing login or database fails at startup — failure

| Field | Value |
|---|---|
| ID | TC-SQL-004 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | Rows `local-parts-missing-password`, `local-parts-missing-database`: startup fails naming the missing variable; no Entra sign-in is used instead. |
| Baseline Status | new-contract — baseline: fails naming `SqlServer:ConnectionString` instead (variables ignored). |
| Trigger | Apply the row's overlay; compose the host. |
| Preconditions | none |
| Expected Response | As `startupFailures.<row>`. |
| Resource Verification | none — startup stops. |
| Negative Verification | Zero outbound requests; no `SqlConnection` created. |
| Data References | `testdata/configuration/sql.overlays.json`, `testdata/expectations/sql/connection.expected.json` |

### TC-SQL-005 Password with connection-string syntax round-trips safely — special-input

| Field | Value |
|---|---|
| ID | TC-SQL-005 |
| Category | special-input |
| Entry Point Type | Public method |
| Entry Point | EP-11 |
| Description | A password containing `;`, `=`, quotes, keywords (`Encrypt=False`, `Trust Server Certificate=True`, `Authentication=…`), non-ASCII and a trailing space becomes only the password. |
| Baseline Status | new-contract |
| Trigger | Apply `sql.overlays.json#local-parts-special-password`; as TC-SQL-001. |
| Preconditions | none |
| Expected Response | A closed `SqlConnection`. |
| Resource Verification | Parsed properties equal `local-parts-special-password.effective` (Password equals the exact variable value). |
| Negative Verification | `Encrypt` ≠ Optional, `TrustServerCertificate` = false, `Authentication` = NotSpecified (no injected keyword took effect). |
| Data References | `testdata/configuration/sql.overlays.json`, `testdata/expectations/sql/connection.expected.json` |

### TC-SQL-006 Unencrypted transport is refused — failure

| Field | Value |
|---|---|
| ID | TC-SQL-006 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | `CONNECTION_SQL_TLS=optional` fails startup instead of weakening encryption. |
| Baseline Status | new-contract |
| Trigger | Apply `sql.overlays.json#local-parts-tls-optional`; compose the host. |
| Preconditions | none |
| Expected Response | As `startupFailures.local-parts-tls-optional`. |
| Resource Verification | none — startup stops. |
| Negative Verification | No connection string with `Encrypt=False`/`Optional` or `TrustServerCertificate=True` is produced; zero outbound requests. |
| Data References | `testdata/configuration/sql.overlays.json`, `testdata/expectations/sql/connection.expected.json` |

### TC-SQL-007 Non-numeric port is refused — boundary

| Field | Value |
|---|---|
| ID | TC-SQL-007 |
| Category | boundary |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | `CONNECTION_SQL_PORT=14x3` fails startup naming the variable, without its value. |
| Baseline Status | new-contract |
| Trigger | Apply `sql.overlays.json#local-parts-bad-port`; compose the host. |
| Preconditions | none |
| Expected Response | As `startupFailures.local-parts-bad-port`. |
| Resource Verification | none — startup stops. |
| Negative Verification | Zero outbound requests. |
| Data References | `testdata/configuration/sql.overlays.json`, `testdata/expectations/sql/connection.expected.json` |

### TC-SQL-008 Radius values and a connection string together are refused — failure

| Field | Value |
|---|---|
| ID | TC-SQL-008 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | Both `CONNECTION_SQL_HOST` and `SqlServer__ConnectionString` set → startup fails naming both; neither silently wins. |
| Baseline Status | new-contract — baseline: `SqlServer__ConnectionString` used. |
| Trigger | Apply `sql.overlays.json#local-parts-with-connection-string`; compose the host. |
| Preconditions | none |
| Expected Response | As `startupFailures.local-parts-with-connection-string`. |
| Resource Verification | none — startup stops. |
| Negative Verification | Zero outbound requests; neither value in the message. |
| Data References | `testdata/configuration/sql.overlays.json`, `testdata/expectations/sql/connection.expected.json` |

### TC-SQL-009 No SQL configuration at all keeps today's failure — failure

| Field | Value |
|---|---|
| ID | TC-SQL-009 |
| Category | failure |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | `DataStore=SqlServer` with neither shape configured still fails naming `SqlServer:ConnectionString` (Key Vault port contract). |
| Baseline Status | existing-behavior (also covered by `StartupRequiredSecretSettingsTests`) |
| Trigger | Base `azlocal.base.env.json` with `SqlServer__ConnectionString` added to `unset`; compose the host. |
| Preconditions | none |
| Expected Response | As `startupFailures.azlocal-missing-everything`. |
| Resource Verification | none — startup stops. |
| Negative Verification | Zero outbound requests. |
| Data References | `testdata/configuration/azlocal.base.env.json`, `testdata/expectations/sql/connection.expected.json` |

### TC-SQL-010 Schema behavior settings are preserved — boundary

| Field | Value |
|---|---|
| ID | TC-SQL-010 |
| Category | boundary |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | On the local shape, `SqlServer__Initialize`, `AllowDatabaseCreation` and `SchemaOptions__AutomaticUpdatesEnabled` bind as on Azure, and the SQL schema/background hosted services are registered as on Azure (not started in tests). |
| Baseline Status | new-contract for the local shape; existing-behavior for the binding and registrations (Azure twin: `azure-msi` with the same three variables added). |
| Trigger | Apply `sql.overlays.json#local-parts`; compose the host; read bound `SqlServerDataStoreConfiguration`; list `IHostedService` implementations from the SQL assemblies. Twin: same on `azure-msi` + the three variables. |
| Preconditions | Hosted services from `Microsoft.Health.SqlServer*`/`Microsoft.Health.Fhir.SqlServer` replaced by not-started stand-ins (as `R4HostComposer`). |
| Expected Response | Options equal `local-parts.options` in both runs. |
| Resource Verification | The set of substituted SQL hosted-service type names is identical in the local run and the Azure twin. |
| Negative Verification | No hosted service is started; zero outbound requests. |
| Data References | `testdata/configuration/sql.overlays.json`, `testdata/expectations/sql/connection.expected.json` |

## Section TC-HOST — App Service / Container Apps → AKS (Arc) with Radius (port 012, tests 013)

Scope: a separate Azure Local deployment definition (Radius `app.bicep`) for the same image, probes, non-root execution, forwarded headers behind ingress TLS, site CA trust, and the `scope.md` disabled-feature settings (Cosmos, ACR, Azure OpenAI, Log Analytics, Network Security Perimeter). Azure templates stay unchanged. Runtime cases compose the R4 host with `configuration/host.overlays.json#local-hosting` (every port's local selection) and therefore run in task 013, after ports 002–010; the Azure twin uses `#azure-aca`. Static cases read repository files only (no image build, no `rad`/`kubectl`, no cluster). Expectations: `testdata/expectations/host/hosting.expected.json`. Allowed hosts: as `outbound-tripwire.hosts.json#allowedOnAzureLocalPaths.TC-HOST`.

### TC-HOST-001 Health probe endpoint answers anonymously — happy-path

| Field | Value |
|---|---|
| ID | TC-HOST-001 |
| Category | happy-path |
| Entry Point Type | HTTP |
| Entry Point | EP-6 `GET /health/check` |
| Description | The probe path used by both the Azure templates and `app.bicep` returns 200 without a token on the Azure Local configuration and on the Azure twin. |
| Baseline Status | existing-behavior for the Azure twin; new-contract for the full local configuration (needs ports 002–010) |
| Trigger | Apply `host.overlays.json#local-hosting` (twin: `#azure-aca`); start the host; send `requests.json#health` with no `Authorization` header. |
| Preconditions | Boundaries substituted per infra table; `IDatabaseStatusReporter` substitute returns `true`. |
| Expected Response | `runtime.health` (200, body contains `description`). |
| Resource Verification | none — read-only. |
| Negative Verification | No `WWW-Authenticate` header; zero requests to forbidden hosts in the local run. |
| Data References | `testdata/configuration/host.overlays.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/host/hosting.expected.json`, `testdata/expectations/host/outbound-tripwire.hosts.json` |

### TC-HOST-002 Forwarded headers from the ingress are honored — boundary

| Field | Value |
|---|---|
| ID | TC-HOST-002 |
| Category | boundary |
| Entry Point Type | HTTP |
| Entry Point | EP-4 `GET /.well-known/smart-configuration` |
| Description | Behind ingress TLS, `X-Forwarded-Proto`/`X-Forwarded-Host` set the public base URL. Rows: `legacy-trust` (`#local-hosting`, no known networks, remote IP 192.0.2.10) → applied; `trusted-network` (`#local-hosting-forwarded-trusted-network`, remote IP 10.244.1.5) → applied; `untrusted-caller` (`#local-hosting-forwarded-trusted-network`, remote IP 192.0.2.10) → ignored. |
| Baseline Status | existing-behavior (`ASPNETCORE_FORWARDEDHEADERS_ENABLED`, `FhirServer:ForwardedHeaders`) |
| Trigger | Start the host; send `requests.json#smart-configuration-forwarded` through `TestServer.SendAsync` setting `HttpContext.Connection.RemoteIpAddress` to the row's IP. |
| Preconditions | Discovery `#keycloak`. |
| Expected Response | 200. Rows `legacy-trust`, `trusted-network`: `introspection_endpoint` = `https://fhir.site.baseline.test/connect/introspect` (`smart-configuration.expected.json#forwarded-keycloak`). Row `untrusted-caller`: `introspection_endpoint` = `http://localhost/connect/introspect`. |
| Resource Verification | none — read-only. |
| Negative Verification | Row `untrusted-caller`: no value in the body contains `fhir.site.baseline.test`. Zero forbidden requests. |
| Data References | `testdata/configuration/host.overlays.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/kc/smart-configuration.expected.json` |

### TC-HOST-003 Disabled-on-Azure-Local features are off — happy-path

| Field | Value |
|---|---|
| ID | TC-HOST-003 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 |
| Description | Cosmos DB, ACR conversion/artifacts and Azure OpenAI are off; authentication and authorization stay on; Key Vault stays unset. |
| Baseline Status | existing-behavior for the settings' effect; new-contract for the combined local configuration |
| Trigger | Apply `#local-hosting`; compose the host; read configuration and resolve services. |
| Preconditions | none |
| Expected Response | Host builds without exception. |
| Resource Verification | `runtime.disabledFeatures`: listed services not registered, configuration values as listed, 0 conversion registries, 0 OCI artifacts with a login server. |
| Negative Verification | No Cosmos client, ACR token request or embedding client created; zero forbidden requests. |
| Data References | `testdata/configuration/host.overlays.json`, `testdata/expectations/host/hosting.expected.json` |

### TC-HOST-004 Full local host starts, serves and restarts without Azure — happy-path

| Field | Value |
|---|---|
| ID | TC-HOST-004 |
| Category | happy-path |
| Entry Point Type | Process startup |
| Entry Point | EP-1 plus EP-2 and EP-3 |
| Description | With every port's local selection, the host starts, serves `/metadata` and an authenticated read, and does the same after a restart (R9), contacting only site services. This is the in-process stand-in for "restart with the link to Azure cut"; the real disconnected restart is UNVERIFIED. |
| Baseline Status | new-contract — baseline: fails at startup naming `SqlServer:ConnectionString` (`host.overlays.json#local-hosting.notes`). |
| Trigger | Apply `#local-hosting`; start; send `requests.json#metadata` and `#read-patient-001` with `<token:kc-reader>`; dispose; compose and start again; repeat both requests. |
| Preconditions | Discovery `#keycloak`; OTLP collector `#acceptAll`; token endpoint `#success`; seeded patient 001. |
| Expected Response | Each run: `/metadata` 200 (`CapabilityStatement`, `fhirVersion 4.0.1`); read → `responses.patient-001-200`. |
| Resource Verification | Every outbound request across both runs went to a host in the TC-HOST allowed list. |
| Negative Verification | Zero requests to any forbidden host or IMDS across both runs; no `Azure.Identity` credential, Blob client, Application Insights or Azure Monitor registration (seams, else UNVERIFIED). |
| Data References | `testdata/configuration/host.overlays.json`, `testdata/inputs/http/requests.json`, `testdata/inputs/identity/discovery-behaviors.json`, `testdata/inputs/http/otlp-collector.responses.json`, `testdata/inputs/credentials/token-endpoint.responses.json`, `testdata/expectations/kc/http-responses.expected.json`, `testdata/expectations/host/outbound-tripwire.hosts.json` |

### TC-HOST-005 Image runs as non-root on port 8080 — happy-path

| Field | Value |
|---|---|
| ID | TC-HOST-005 |
| Category | happy-path |
| Entry Point Type | Deployment definition |
| Entry Point | EP-12 `build/docker/Dockerfile` (runtime stage) |
| Description | The single image used on both targets keeps `USER app`, port 8080 and its entry point. |
| Baseline Status | existing-behavior |
| Trigger | Read the file; locate the last `FROM` stage. |
| Preconditions | none |
| Expected Response | `static.dockerfile`: all lines present in the runtime stage; `ASPNETCORE_URLS=http://+:8080` present. |
| Resource Verification | none — file read. |
| Negative Verification | No `USER root` / `USER 0` in the runtime stage. |
| Data References | `testdata/expectations/host/hosting.expected.json` |

### TC-HOST-006 Azure templates and protected folders are untouched — happy-path

| Field | Value |
|---|---|
| ID | TC-HOST-006 |
| Category | happy-path |
| Entry Point Type | Deployment definition |
| Entry Point | EP-12 `samples/templates/**`, `samples/azure-local/k3d/**`, `samples/azure-local/aks/**` |
| Description | Azure deployments are preserved and the user-protected folders are unchanged. |
| Baseline Status | existing-behavior |
| Trigger | Compare `git hash-object` of each template with the blob at the snapshot HEAD; `git diff --quiet HEAD -- samples/azure-local/k3d`; compare the `aks` listing/hashes with the pre-task record of task 012. |
| Preconditions | none |
| Expected Response | All equal; `git diff` exit code 0. |
| Resource Verification | `static.azureTemplatesUnchanged`, `static.protectedPaths`. |
| Negative Verification | No file added under `samples/templates/**`, `samples/azure-local/k3d/**` or `samples/azure-local/aks/**`. |
| Data References | `testdata/expectations/host/hosting.expected.json` |

### TC-HOST-007 Radius application definition for the R4 host — happy-path

| Field | Value |
|---|---|
| ID | TC-HOST-007 |
| Category | happy-path |
| Entry Point Type | Deployment definition |
| Entry Point | EP-12 new `app.bicep` |
| Description | A separate local definition declares portable resources, probes, non-root execution and every local setting, with secrets from Kubernetes Secrets. |
| Baseline Status | new-contract — baseline: no Radius definition exists. |
| Trigger | Locate the file per `static.radiusDefinition.pathRule`; read it as text. `bicep build`/`rad` are not run (UNVERIFIED). |
| Preconditions | Task 012 recorded the path. |
| Expected Response | Exactly one file matches the path rule. |
| Resource Verification | Every item in `static.radiusDefinition.mustContain` is present. |
| Negative Verification | See TC-HOST-009. |
| Data References | `testdata/expectations/host/hosting.expected.json`, `testdata/configuration/host.overlays.json` |

### TC-HOST-008 Unhealthy storage turns the probe to 503 — failure

| Field | Value |
|---|---|
| ID | TC-HOST-008 |
| Category | failure |
| Entry Point Type | HTTP |
| Entry Point | EP-6 `GET /health/check` |
| Description | If storage is still not initialized after 5 minutes, the probe fails so Kubernetes restarts or withholds traffic, on both targets. |
| Baseline Status | existing-behavior (`StorageInitializedHealthCheck` → Unhealthy; ASP.NET Core maps Unhealthy to 503) |
| Trigger | Apply `#local-hosting` (twin `#azure-aca`); start the host without publishing `SearchParametersInitializedNotification`; then set `Microsoft.Health.Fhir.Core.Extensions.ClockResolver.TimeProvider` to a provider whose `GetUtcNow()` is real now + 6 minutes (as existing tests do with `Mock.Property(() => ClockResolver.TimeProvider, …)`); send `requests.json#health`; restore the provider. |
| Preconditions | `IDatabaseStatusReporter.IsCustomerManagerKeyProperlySetAsync` substitute returns `true`. |
| Expected Response | 503; JSON body `details` contains an entry with `name` = `StorageInitializedHealthCheck` and `status` = `Unhealthy`. |
| Resource Verification | none — read-only. |
| Negative Verification | Zero forbidden requests; no `WWW-Authenticate` header. |
| Data References | `testdata/configuration/host.overlays.json`, `testdata/inputs/http/requests.json`, `testdata/expectations/host/hosting.expected.json` |

### TC-HOST-009 Radius definition has no Azure resource, identity or secret — failure

| Field | Value |
|---|---|
| ID | TC-HOST-009 |
| Category | failure |
| Entry Point Type | Deployment definition |
| Entry Point | EP-12 new `app.bicep` |
| Description | Negative contract: the local definition must not provision or reference Azure services turned off or replaced on Azure Local, and must not carry literal secrets. |
| Baseline Status | new-contract |
| Trigger | As TC-HOST-007. |
| Preconditions | Task 012 recorded the path. |
| Expected Response | The check reports zero matches. |
| Resource Verification | none — file read. |
| Negative Verification | No item of `static.radiusDefinition.mustNotContain` occurs (case-insensitive substring match; the last item is checked as: no `Password=` and no value matching `[A-Za-z0-9+/]{40,}={0,2}`). |
| Data References | `testdata/expectations/host/hosting.expected.json` |

## Case Counts

Counted from the case tables (script check in the baseline summary). "Status" is the leading baseline status of each case; mixed cases (TC-OTEL-009, TC-MI-005, TC-SQL-010, TC-HOST-001, TC-HOST-003) are counted by their first status and explain the split in their row.

| Section | Trait | happy-path | boundary | special-input | failure | Total | existing-behavior | new-contract |
|---|---|---|---|---|---|---|---|---|
| TC-OTEL | `TelemetryOtlp` | 4 | 2 | 1 | 3 | 10 | 3 | 7 |
| TC-KC | `KeycloakAuthentication` | 4 | 1 | 2 | 7 | 14 | 13 | 1 |
| TC-MI | `ServiceCredentials` | 3 | 2 | 1 | 4 | 10 | 1 | 9 |
| TC-S3 | `S3ObjectStorage` | 6 | 4 | 2 | 6 | 18 | 1 | 17 |
| TC-SQL | `SqlServerContainer` | 3 | 2 | 1 | 4 | 10 | 3 | 7 |
| TC-HOST | `AzureLocalHosting` | 6 | 1 | 0 | 2 | 9 | 6 | 3 |
| **Total** | | **26** | **12** | **7** | **26** | **71** | **27** | **44** |

TC-KC cases 002–010, 012 and 014 are existing-behavior *by configuration only*: the snapshot's JWT bearer and SMART code is authority-based, so a Keycloak-shaped configuration is expected to work unchanged; task 005 confirms this. TC-HOST has no special-input case: the hosting port changes no input parsing (special-input coverage for the same entry points is in TC-KC-009/012 and TC-S3-004/011).
## Required Field Checklist (Freeze Gate)

Validated on 2026-12-10 for all 71 cases.

- [x] **ID** unique, formatted `TC-<SECTION>-<NNN>` with the section prefixes required by the task (`TC-OTEL`, `TC-KC`, `TC-MI`, `TC-S3`, `TC-SQL`, `TC-HOST`).
- [x] **Category** is one of `happy-path`, `boundary`, `special-input`, `failure`.
- [x] **Entry Point Type** is one of `Process startup`, `HTTP`, `Public method`, `Deployment definition` (the first and last extend the template catalog, as in the Key Vault port's bundle, because the migrated behavior lives in host composition and deployment files).
- [x] **Entry Point** names an EP-ID from the inventory and the exact production identifier.
- [x] **Trigger** names the configuration overlay, request, token and inputs by file reference.
- [x] **Preconditions** enumerated; seed data and substitutes referenced under `testdata/`.
- [x] **Expected Response** gives exact status/type/message references or the exact return value.
- [x] **Resource Verification** has at least one bullet or `none` with a reason.
- [x] **Negative Verification** present for every case (mandatory ones: all `failure` cases).
- [x] **Data References** complete; every path exists under `testdata/` (checked by script, see the baseline summary).

## Coverage Gate

- [x] Every entry point EP-1…EP-12 is the `Entry Point` of ≥1 `happy-path` case (EP-5 happy-path on Azure is covered by the existing `AadSmartOnFhirProxyControllerTests`/`MvcTests`).
- [x] Every entry point is the `Entry Point` of ≥1 `failure` case, existing or new. EP-2: existing token-in-query 400 (`R4HostHttpContractTests`) and TC-OTEL-010. EP-11: SQL configuration errors fail fast at EP-1 by design (TC-SQL-004/006/007/008); a request-time failure needs a real SQL Server and is **UNVERIFIED** (validation.md #4).
- [x] Each section covers the four buckets where applicable (TC-HOST has no special-input, see note above).
- [x] Entity examples use 2–5 records (2 seeded patients, 3 import lines, 3 export lines, 6 seeded objects).
- [x] No banned phrasing; no service-specific SDK type is used as an expected *output*. SDK type names appear only to identify the Azure implementation that must stay selected on Azure or must not be selected on Azure Local.

## UNVERIFIED by design (never report as passed)

Wire compatibility and authentication against a real OpenTelemetry Collector, Keycloak (with Active Directory federation), SeaweedFS, SQL Server 2025 container (schema with vector types), Kubernetes token projection/rotation, `SSL_CERT_FILE` trust on Linux, `bicep build`/`rad deploy`, ingress TLS, and a restart with the link to Azure physically cut. Any assertion that needs a production seam the port did not provide (R4) is also UNVERIFIED.

