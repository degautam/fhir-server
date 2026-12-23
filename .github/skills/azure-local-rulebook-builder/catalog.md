# Azure Local catalog

The rulebook builder reads this file to find Azure dependencies in an application and to offer the
alternatives this library describes. Each alternative with a skill points to a porting skill in
`resources/<slug>/skills/`. Keep this file in step with the guides: when a guide adds an alternative or a
skill, add it here.

Alternatives are examples this project explored, not Microsoft recommendations. The builder lists them
in the order below, without ranking them.

## Services with a guide

| ID | Azure service | Guide | Detection signals |
|---|---|---|---|
| `blob-storage` | Azure Blob Storage | [Storage account](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/storage-account/README.md) | Packages `Azure.Storage.Blobs`, `WindowsAzure.Storage`, `Microsoft.Azure.Storage.Blob`. Code `BlobServiceClient`, `BlobContainerClient`. Settings with `.blob.core.windows.net`. |
| `key-vault` | Azure Key Vault | [Key Vault](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/key-vault/README.md) | Packages `Azure.Security.KeyVault.*`, `Azure.Extensions.AspNetCore.Configuration.Secrets`. Code `AddAzureKeyVault`, `SecretClient`. Settings with `.vault.azure.net`. |
| `application-insights` | Application Insights, Azure Monitor | [Application Insights](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/application-insights/README.md) | Packages `Microsoft.ApplicationInsights*`, `Azure.Monitor.OpenTelemetry.*`. Code `AddApplicationInsightsTelemetry`, `UseAzureMonitor`, `TelemetryClient`. Settings `APPLICATIONINSIGHTS_CONNECTION_STRING`, `InstrumentationKey`. |
| `entra-id` | Microsoft Entra ID, user sign-in | [Entra ID](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/entra-id/README.md) | Packages `Microsoft.Identity.Web`, `Microsoft.Identity.Client`, `@azure/msal-browser`. Code `AddMicrosoftIdentityWebApi`, `AddJwtBearer` with a `login.microsoftonline.com` authority. Settings section `AzureAd`. |
| `workload-identity` | Microsoft Entra Workload ID | [Workload identity](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/workload-identity/README.md) | Code `WorkloadIdentityCredential`. Settings `AZURE_FEDERATED_TOKEN_FILE`. Kubernetes label `azure.workload.identity/use`. |
| `managed-identity` | Managed identity, system- or user-assigned | [User-assigned identity](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/user-assigned-identity/README.md) | Code `ManagedIdentityCredential`, `DefaultAzureCredential`. Connection strings with `Authentication=Active Directory Managed Identity` or `Active Directory Default`. |
| `azure-sql` | Azure SQL Database | [SQL Database](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/sql-database/README.md) (pending) | Package `Microsoft.Data.SqlClient.Extensions.Azure`. Connection strings with `.database.windows.net` or `Authentication=Active Directory`. Templates with `Microsoft.Sql/servers`. |
| `postgresql` | Azure Database for PostgreSQL | [PostgreSQL](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/postgresql/README.md) | Connection strings with `.postgres.database.azure.com`. Templates with `Microsoft.DBforPostgreSQL`. |
| `service-bus` | Azure Service Bus | [Service Bus](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/service-bus/README.md) | Packages `Azure.Messaging.ServiceBus`, `Microsoft.Azure.ServiceBus`. Settings with `.servicebus.windows.net`. |
| `container-hosting` | Azure Container Apps, App Service | [Container Apps and App Service](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/container-apps/README.md) (pending) | Templates with `Microsoft.App/containerApps` or `Microsoft.Web/sites`. `azure.yaml` with `host: containerapp` or `host: appservice`. |
| `action-groups` | Azure Monitor action groups, alerts | [Action groups](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/action-groups/README.md) | Templates with `Microsoft.Insights/actionGroups`, `metricAlerts`, `scheduledQueryRules`. |
| `virtual-network` | Azure Virtual Network | [Virtual network](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/virtual-network/README.md) | Templates with `Microsoft.Network/virtualNetworks`, `privateEndpoints`. |
| `network-watcher` | Azure Network Watcher | [Network Watcher](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/network-watcher/README.md) | Templates with `Microsoft.Network/networkWatchers`, `connectionMonitors`. |

"Pending" means the guide is being written. Its skill exists, but the guide link may not work yet.

## Alternatives

`Kind` says what the port changes: `code` changes the application, `deployment` changes how it's
deployed, `platform` is set up by the platform team and needs no application change.

| Service ID | Option label | Skill | Kind | Recipe |
|---|---|---|---|---|
| `blob-storage` | SeaweedFS (S3 API) | `azure-blob-storage-to-seaweedfs-s3` | code | [SeaweedFS](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/object-storage/azure-local/seaweedfs/seaweedfs-objectstorage.bicep) |
| `key-vault` | Kubernetes Secrets, synced from Key Vault by the Secret Store extension | `azure-key-vault-to-secret-store-extension` | code | None |
| `key-vault` | Kubernetes Secrets, created on site | `azure-key-vault-to-secret-store-extension` | code | None |
| `application-insights` | OpenTelemetry Collector over OTLP (Prometheus, Loki, Tempo, Grafana) | `application-insights-to-opentelemetry-otlp` | code | Set by the Recipe Pack (`otlpEndpoint`) |
| `entra-id` | Keycloak with Active Directory | `entra-id-to-keycloak-oidc` | code | None |
| `workload-identity` | Keycloak, trusting Kubernetes service account tokens | `entra-workload-identity-to-keycloak` | code | Set by the Recipe Pack (`oauthIssuer`) |
| `managed-identity` | Keycloak, or credentials from Kubernetes Secrets | `azure-managed-identity-to-keycloak` | code | Set by the Recipe Pack (`oauthIssuer`) |
| `azure-sql` | SQL Server in a container | `azure-sql-to-sql-server-container` | code | [SQL Server](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/sql-database/azure-local/sql-server/mssql-database.bicep) |
| `postgresql` | CloudNativePG | `azure-postgresql-to-cloudnative-pg` | code | [CloudNativePG](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/postgresql-database/azure-local/cloudnative-pg/postgres-database.bicep) |
| `postgresql` | PostgreSQL container | `azure-postgresql-to-postgresql-container` | code | [PostgreSQL](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/postgresql-database/azure-local/postgres/postgres-database.bicep) |
| `service-bus` | RabbitMQ | `azure-service-bus-to-rabbitmq` | code | [RabbitMQ](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/message-queue/azure-local/rabbitmq/rabbitmq-queue.bicep), [RabbitMQ operators](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/message-queue/azure-local/rabbitmq-cluster-operator/rabbitmq-queue.bicep) |
| `container-hosting` | AKS enabled by Azure Arc, deployed with Radius | `azure-container-apps-to-aks-radius` | deployment | [Containers](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/kubernetes/kubernetes-containers.bicep), [routes](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/kubernetes/kubernetes-routes.bicep) |
| `action-groups` | Prometheus Alertmanager | None | platform | None |
| `virtual-network` | Logical network | None | platform | None |
| `network-watcher` | No alternative evaluated; see the guide | None | platform | None |

Each guide also lists alternatives this project didn't evaluate. They have no skill. The builder offers
them through the option **Another alternative from the guide**.

## Services without a guide

Any other Azure dependency, for example Azure Cosmos DB, Azure OpenAI, Azure Container Registry, Event
Hubs, Event Grid, Azure Cache for Redis, App Configuration, Azure Functions, Azure Files, Queue storage or
Table storage. The builder detects them from package names starting with `Azure.` or `Microsoft.Azure.`,
and from Azure host names in settings (`*.azure.com`, `*.windows.net`, `*.azurecr.io`). It offers no
alternative and records each one as a gap.
