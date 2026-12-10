---
name: azure-managed-identity-to-keycloak
description: Migrate a .NET application that signs in with an Azure managed identity (ManagedIdentityCredential, DefaultAzureCredential, system- or user-assigned) to Azure Local, replacing each use with a Keycloak service account token for calls to its own services, or with the downstream service's own credentials from Kubernetes Secrets, such as SQL logins and S3 keys.
---

# Azure managed identity to Keycloak and on-site credentials on Azure Local

Managed identities are issued by Entra ID and accepted by Azure services, so they don't work on Azure
Local. There, each use of a managed identity is replaced by what the service it calls accepts:

- your own services, and on-site services that trust the realm, accept a **Keycloak** access token for
  the service's own Keycloak client;
- databases and object stores accept **their own credentials**, generated on site and given to the
  container from Kubernetes Secrets.

| | |
|---|---|
| Guide | [Azure user-assigned managed identity → Azure Local](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/user-assigned-identity/README.md) |
| Alternative | [Keycloak](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/user-assigned-identity/alternatives/keycloak.md) |
| Recipe | None. The [Azure Local Recipe Pack](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipe-packs/azure-local.bicep) sets the identity variables and gives containers their Secrets. |
| Portability class | `adapter-required` |
| Status | Draft. Based on the library's samples; not yet validated by a customer port. |

## When to use

Use this skill when the rulebook maps managed identity to Keycloak, and the application uses
`ManagedIdentityCredential`, `DefaultAzureCredential`, or connection strings with
`Authentication=Active Directory Managed Identity` or `Active Directory Default`.

This skill decides what replaces each use. The detailed change for each downstream service is in that
service's skill, for example `azure-sql-to-sql-server-container` or
`azure-blob-storage-to-seaweedfs-s3`.

## Inputs from the rulebook

- Whether the Azure path stays (both targets, the default) or is removed (Azure Local only).
- The alternative chosen for each Azure service the identity is used with.

## What carries over

- One identity per service, set up before the service is deployed.
- No secret in the application for calls to your own services.
- The roles the called services check.

## Steps

1. **List every use of the managed identity.** For each, record the credential type, system- or
   user-assigned (`ManagedIdentityId`, client ID), the scope requested, and the service that receives
   the token.
2. **Decide what replaces each use**, with the table in [Replacement map](#replacement-map). Record the
   decision in the plan.
3. **For calls to your own services,** use the service's Keycloak client: exchange the pod's service
   account token at Keycloak, as the `entra-workload-identity-to-keycloak` skill describes.
4. **For a database or object store,** read the service's own credentials from configuration, filled
   from a Kubernetes Secret, as that service's skill describes. Don't create an identity in Keycloak for
   it.
5. **For an Azure service with no Azure Local alternative in the rulebook,** stop and record it as a
   gap. Don't keep a managed identity on the Azure Local path.
6. **Choose the credential at startup from configuration,** never by trying one and falling back to
   another. Replace `DefaultAzureCredential` on the Azure Local path: its chain tries several sources and
   hides which one is used.
7. **Hand the identity requirements to the platform team:** one Keycloak client per service that calls
   your own services, the roles it needs, and the Secrets each service needs. Write them in the plan.
8. **Add tests** (see [Verification](#verification)).
9. **If the rulebook says Azure Local only,** remove `Azure.Identity` if nothing else uses it, in a
   separate commit.

## Replacement map

| Managed identity used for | On Azure Local | Skill |
|---|---|---|
| Your own APIs, app roles on their registration | Keycloak client with a service account; client roles of the called service, in `roles` | `entra-workload-identity-to-keycloak` |
| Azure SQL Database | SQL login, password from a Kubernetes Secret | `azure-sql-to-sql-server-container` |
| Azure Database for PostgreSQL | PostgreSQL role, password from a Kubernetes Secret | `azure-postgresql-to-cloudnative-pg`, `azure-postgresql-to-postgresql-container` |
| Blob Storage | S3 access keys for the namespace | `azure-blob-storage-to-seaweedfs-s3` |
| Service Bus | Keycloak access token accepted by RabbitMQ | `azure-service-bus-to-rabbitmq` |
| Key Vault | Kubernetes Secrets read as settings | `azure-key-vault-to-secret-store-extension` |
| Application Insights, Azure Monitor | None needed: the collector is on site | `application-insights-to-opentelemetry-otlp` |
| Another Azure service | No alternative; a gap | None |

## Concept map

| Managed identity | Keycloak | |
|---|---|---|
| User-assigned identity, a separate resource | Confidential client with a service account | One per service |
| System-assigned identity, tied to the compute | Client for the service, created before it's deployed | |
| One identity shared by several resources | One service account shared by those workloads | Keycloak trusts one service account per client. |
| Azure role assignments | Client roles and claims in the token | Each called service checks them. |
| Activity log, sign-in logs | Keycloak events, turned on per realm | |

## Configuration

| Variable | From |
|---|---|
| `IDENTITY_TOKEN_FILE`, `IDENTITY_CLIENT_ID`, `IDENTITY_TOKEN_ENDPOINT` | The Recipe Pack, on every container |
| Database and object store credentials | Kubernetes Secrets, through the Recipe Pack (`containerEnvFromSecrets`, object store keys) |
| `SSL_CERT_FILE` | The Recipe Pack, on every container |

## Sample code

```csharp
// Choose explicitly, from what the platform set.
public static TokenCredential? CreateAzureCredential(IConfiguration configuration) =>
    string.IsNullOrWhiteSpace(configuration["AZURE_CLIENT_ID"])
        ? null
        : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(configuration["AZURE_CLIENT_ID"]));

// Azure Local: no Azure credential. Each client gets its own credentials instead:
// SQL login from SQL_USERNAME / SQL_PASSWORD, S3 keys from the connection, and a Keycloak
// token for calls to the application's own services.
```

The Order Management sample chooses between the identities in
[WorkloadIdentity.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/src/OrderManagement.Shared/Identity/WorkloadIdentity.cs)
and between a database token and a password in
[DatabaseLogin.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/src/OrderManagement.Shared/Identity/DatabaseLogin.cs).

## Don't

- Don't keep `DefaultAzureCredential` or `ManagedIdentityCredential` on the Azure Local path.
- Don't fall back from one credential to another after a failure.
- Don't create one shared credential for every downstream service.
- Don't store credentials in source or committed configuration.

## Verification

- `dotnet build` succeeds, and existing tests pass.
- Unit tests cover the credential chosen for each downstream service on each target, and a clear error
  when a required credential is missing.
- With the Azure Local configuration, no `ManagedIdentityCredential` or `DefaultAzureCredential` is
  created. Search the Azure Local code path for them.
- Each downstream service's skill passes its own verification.

## Known limitations

- Azure services don't accept Keycloak tokens.
- Nothing translates Azure role assignments into Keycloak roles. Record which role each client role
  replaces.
- The site runs Keycloak.
