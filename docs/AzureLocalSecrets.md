# Secrets on Azure Local

This page describes how the FHIR server's web host reads its secret-backed settings on Azure and on
Azure Local. It covers the **R4** web host. R4B, R5 and STU3 share the same code, but they are not yet
configured or verified for Azure Local.

## How the source is chosen

The source is chosen once, at startup, from the setting `KeyVault:Endpoint`.

| Setting | On Azure | On Azure Local |
|---|---|---|
| `KeyVault:Endpoint` | The Azure Key Vault URI | Unset or empty |
| Each secret-backed setting `Section:Key` | Key Vault secret `Section--Key` | Environment variable `Section__Key`, from a Kubernetes Secret created on site |

- **Azure.** Key Vault is added as a configuration source after the environment variables and the
  command line, so a vault secret overrides them. It uses the system-assigned managed identity. The
  committed `appsettings.json` keeps `KeyVault:Endpoint` set to `null`; deployments supply it.
- **Azure Local.** Leave `KeyVault:Endpoint` unset. The application creates no Key Vault client and no
  Azure credential, and never calls Key Vault, even when a value is missing. Settings are read from
  environment variables, with `__` in place of `:`. An environment value that holds a JSON object is
  also expanded into child settings, for example
  `FhirServer__CoreFeatures__Versioning__ResourceTypeOverrides={"patient":"versioned-update"}`.
- A `KeyVault:Endpoint` that is whitespace or isn't a valid URI stops startup with an error that names
  the setting. It doesn't select either source silently.

## Secret-backed settings

Names only; values are never recorded. The deployed vault's inventory can't be enumerated from source.

| Setting | Key Vault secret (Azure) | Environment variable (Azure Local) | Required |
|---|---|---|---|
| `SqlServer:ConnectionString` | `SqlServer--ConnectionString` | `SqlServer__ConnectionString` | Yes, when `DataStore` is `SqlServer`. Startup fails naming the setting when it is missing or blank. |
| `CosmosDb:Host`, `CosmosDb:Key` | `CosmosDb--Host`, `CosmosDb--Key` | `CosmosDb__Host`, `CosmosDb__Key` | No. Cosmos DB is turned off on Azure Local. |
| `FhirServer:CoreFeatures:FhirSdkProvider:SystemDefault` (and `:Import`, `:FhirPath`) | `FhirServer--CoreFeatures--FhirSdkProvider--SystemDefault` | `FhirServer__CoreFeatures__FhirSdkProvider__SystemDefault` | No. Validated when present. |
| `FhirServer:Operations:Export:StorageAccountConnection` | `FhirServer--Operations--Export--StorageAccountConnection` | `FhirServer__Operations__Export__StorageAccountConnection` | No. Used by export when no storage URI is set. |
| `FhirServer:Operations:IntegrationDataStore:StorageAccountConnection` | `FhirServer--Operations--IntegrationDataStore--StorageAccountConnection` | `FhirServer__Operations__IntegrationDataStore__StorageAccountConnection` | No. Used by import on first use. |
| `Telemetry:ConnectionString`, `Telemetry:InstrumentationKey` | `Telemetry--ConnectionString`, `Telemetry--InstrumentationKey` | `Telemetry__ConnectionString`, `Telemetry__InstrumentationKey` | No. Telemetry is off when blank. |

A Key Vault secret whose name has a single `-` keeps it literally. The application performs no Key
Vault key operations (sign, encrypt or wrap), so there is no offline gap for keys.

## Platform responsibilities on Azure Local

- The platform team **generates the secrets on site**, with its own setup scripts, and stores them as
  Kubernetes Secrets. The Key Vault Secret Store extension isn't used, and no link to Azure is needed.
- The Recipe Pack gives each Secret to the container as environment variables through
  `containerEnvFromSecrets`. The Secret's keys are the environment variable names in the table above.
- **Rotation.** The platform rotates values with its own rotation scripts. The application reads
  environment variables only when the process starts, so **restart the workload** after a rotation.
  There is no hot reload.
- Don't put secret values in the application definition, committed configuration or logs.

## Not covered yet

These Azure Local prerequisites belong to later ports or to the platform, and are **deferred**:

- Selecting `DataStore=SqlServer` with SQL login credentials (SQL Server port).
- Turning off ACR-dependent conversion (`FhirServer:Operations:ConvertData:Enabled=false`) and Azure
  embeddings (`FhirServer:CoreFeatures:VectorSearch:Enabled=false`).
- Telemetry over OTLP, sign-in with Keycloak, managed identity replacement and object storage.
- Site CA trust, registry, ingress, network controls, Log Analytics and Network Security Perimeter
  omissions in the local deployment.

Until those ports are done, the host isn't ready to run disconnected; only its secrets no longer need Azure.
