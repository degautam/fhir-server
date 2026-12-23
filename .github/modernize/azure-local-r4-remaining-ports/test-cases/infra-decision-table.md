# Infra Decision Table

> This document is part of the **frozen baseline bundle** of task `001-setupBaseline` (`.github/modernize/azure-local-r4-remaining-ports/`). It records, for every external dependency the R4 host talks to on Azure or Azure Local in the scope of ports 2–7, how the integration tests exercise it. The decision is made once here and reused as-is by tasks `003`, `005`, `007`, `009`, `011` and `013`; verification does not re-decide.

## Metadata

| Field | Value |
|-------|-------|
| Project | Microsoft FHIR Server (`microsoft/fhir-server`) |
| Module | `R4WEB` (`src/Microsoft.Health.Fhir.R4.Web` and its deployment definition) |
| Migration Scope | Azure and Azure Local: App Insights/Azure Monitor → OTLP; Entra ID → Keycloak; managed identity → Keycloak service account / native credentials; Azure Blob → SeaweedFS S3; Azure SQL + Entra/MI → SQL Server container with SQL login; App Service/ACA → AKS (Arc) + Radius |
| Integration Test Environment | mock (user-confirmed in the plan questionnaire: "Integration testing? → Yes, after each port, with mocked dependencies"; hard constraint: no provisioning, no Azure contact, no containers/emulators) |
| Created At | 2026-12-10 |
| `infra/` Snapshot | infra-missing |
| Status | baseline (frozen) |

## Decision Table

| Dependency | Infra Match | Decision | Auth Method | Reason |
|---|---|---|---|---|
| Application Insights / Azure Monitor ingestion (synthetic `ingest.baseline.test`; real `*.applicationinsights.azure.com`, `*.monitor.azure.com`) | No | mock | n/a | infra-missing and mode is mock; Azure-branch cases assert registration only and delivery is UNVERIFIED. |
| OpenTelemetry Collector, OTLP http/protobuf (`otel-collector.baseline.test:4318`) | No | mock | n/a | infra-missing and mode is mock; substituted OTLP transport records requests (`inputs/http/otlp-collector.responses.json`); no container is run. |
| Entra ID OIDC discovery and JWKS (synthetic `entra.baseline.test`) | No | mock | n/a | infra-missing and mode is mock; Entra has no emulator; substituted identity-discovery handler serves `inputs/identity/openid-configuration.entra.json` and a runtime JWK. |
| Keycloak realm `fhir` OIDC discovery and JWKS (`keycloak.baseline.test/realms/fhir`) | No | mock | n/a | infra-missing and mode is mock; substituted identity-discovery handler serves `inputs/identity/openid-configuration.keycloak.json` and a runtime JWK. |
| Keycloak token endpoint for the workload client (`…/protocol/openid-connect/token`) | No | mock | n/a | infra-missing and mode is mock; substituted transport serves `inputs/credentials/token-endpoint.responses.json`. |
| Azure managed identity / IMDS (`169.254.169.254`) and `Azure.Identity` credentials (`ManagedIdentityCredential`, `DefaultAzureCredential`) | No | mock | n/a | infra-missing and mode is mock; never reached on local paths (tripwire), substituted credential/initializer on Azure paths. |
| Kubernetes projected service-account token file (`IDENTITY_TOKEN_FILE`) and site CA file (`SSL_CERT_FILE`) | No | mock | n/a | infra-missing and mode is mock; per-test temporary files with synthetic content (`inputs/credentials/mounted-files.json`). |
| Azure Blob Storage transport for `$export`, `$import`, anonymization config (`baselinestorage.blob.core.windows.net`) | No | mock | n/a | infra-missing and mode is mock; Azure branch uses substituted client initializers; no Azurite (no containers/emulators allowed). |
| SeaweedFS S3 API, bucket `fhir.exports` (`seaweedfs.baseline.test:8333`) | No | mock | n/a | infra-missing and mode is mock; in-memory S3 substitute (`inputs/storage/s3-store.seed.json`); SeaweedFS container not run (constraint). |
| SQL Server: Azure SQL (`sql-baseline.database.windows.net`) and SQL Server container (`mssql.baseline.test:1433`, database `fhir_azlocal`) | No | mock | n/a | infra-missing and mode is mock; data store, search and SQL hosted services substituted; TC-SQL resolves the production connection builder but never opens a connection. |
| Azure Cosmos DB (`DataStore=CosmosDb`) | No | mock | n/a | infra-missing and mode is mock; turned off on Azure Local (scope.md); Cosmos initializer/collection setup substituted only where selected. |
| Azure Container Registry (convert-data templates, OCI anonymization artifacts) | No | mock | n/a | infra-missing and mode is mock; turned off on Azure Local (`ConvertData:Enabled=false`, no registries); any ACR request is a tripwire violation. |
| Azure OpenAI embeddings (`AzureFoundryEmbeddingClient`) | No | mock | n/a | infra-missing and mode is mock; turned off on Azure Local (`VectorSearch:Enabled=false`); the client must not be registered. |
| Azure Key Vault (configuration source) | No | mock | n/a | infra-missing and mode is mock; already ported, `KeyVault:Endpoint` unset on Azure Local; Azure branch keeps the Key Vault port's substituted vault. |
| Kubernetes / AKS (Arc) / Radius (`rad`), Recipe Pack, ingress | No | mock | n/a | infra-missing and mode is mock; static file checks only (TC-HOST-005…007, 009); no cluster, `kubectl`, `rad` or `bicep build`. |
| Azure Log Analytics and Network Security Perimeter (deployment-only) | No | mock | n/a | infra-missing and mode is mock; checked statically as absent from the Radius definition (TC-HOST-009); Azure templates unchanged (TC-HOST-006). |

## What stays real in test scope

Configuration composition (`Program.CreateWebHostBuilder`, `ConfigureAppConfiguration`, environment and command-line sources), options binding and validation, `Startup.ConfigureServices`/`Configure`, dependency injection, the production telemetry/credential/storage/SQL-connection selection, the JWT bearer handler, `RoleBasedFhirAuthorizationService`, SMART configuration and OIDC discovery logic, health checks, forwarded-headers middleware and the MVC pipeline. Test code substitutes only the rows above, at their transport or store interface.

## Consequences (binding)

- Every check against a real Collector, Keycloak, SeaweedFS, SQL Server, Kubernetes or Radius is reported **UNVERIFIED** (`rulebook/validation.md` #4), never as passed.
- A dependency row may not be split per test case. A failure-injection need that this table cannot satisfy requires a re-freeze.
