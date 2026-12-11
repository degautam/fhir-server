---
name: azure-key-vault-to-secret-store-extension
description: Migrate a .NET application that reads secrets from Azure Key Vault (AddAzureKeyVault configuration provider, SecretClient, Azure.Extensions.AspNetCore.Configuration.Secrets) to Azure Local, where secrets arrive as Kubernetes Secrets, synced from Key Vault by the Azure Key Vault Secret Store extension or generated on site, and the application reads them as environment variables or mounted files.
---

# Azure Key Vault to Kubernetes Secrets on Azure Local

Apps on Azure Local need their secrets on site, even when the link to Azure is down. On Azure Local the
application doesn't call Key Vault. It reads Kubernetes Secrets, which come from one of two places:

- **synced from Key Vault** by the Azure Key Vault Secret Store extension, an Arc extension that copies
  secrets into the cluster on a schedule while the site is connected; or
- **generated on site**, for credentials that only matter there, such as database passwords and object
  store keys.

Either way, the application reads environment variables or files, so its code doesn't depend on Key
Vault.

| | |
|---|---|
| Guide | [Azure Key Vault → Azure Local](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/key-vault/README.md) |
| Alternative | [Key Vault with the Secret Store extension](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/key-vault/alternatives/secret-store-extension.md) |
| Recipe | None. The Recipe Pack gives containers Secrets through `containerEnvFromSecrets`. |
| Portability class | `adapter-required` |
| Status | Draft. Based on the library's samples; not yet validated by a customer port. |

## When to use

Use this skill when the rulebook maps Azure Key Vault to Kubernetes Secrets, and the application reads
secrets with `AddAzureKeyVault`, `SecretClient`, or the Key Vault Secrets Provider (CSI driver) on AKS.

Don't use it for Key Vault **keys** used to sign, encrypt or wrap: those operations run in Key Vault and
need the link to Azure. Record them as gaps.

## Inputs from the rulebook

- Whether the Azure path stays (both targets, the default) or is removed (Azure Local only).
- For each secret, its source on Azure Local: **synced from Key Vault** or **generated on site**.
- Whether the application must pick up a changed secret without a restart.

## What carries over

- Secret names and values. Key Vault stays the source of truth for synced secrets.
- The configuration keys the application reads. A Key Vault secret named `Section--Key` becomes the
  setting `Section:Key`; on Azure Local it arrives as the environment variable `Section__Key`.
- Apps that already read mounted files on AKS keep their code.

## Steps

1. **List every secret the application reads,** and how: the configuration provider (`AddAzureKeyVault`
   with a vault URI, often from `KeyVault:Endpoint` or similar), `SecretClient.GetSecretAsync`, or files
   from the CSI driver. Record each secret's name and the setting it becomes.
2. **Read secrets through configuration.** Replace direct `SecretClient` calls with reading
   `IConfiguration` or bound options, so the value can come from any source.
3. **Make the Key Vault provider optional.** Add it only when a vault endpoint is configured. On Azure
   Local, leave the endpoint empty, and the secrets come from environment variables. Don't fall back to
   Key Vault when a value is missing; fail at startup with the setting's name.
4. **Map each secret to an environment variable** named as the setting with `__` for `:`, for example
   `Section__Key`. Kubernetes Secret keys become those variable names when the Recipe Pack gives the
   Secret to the container (`containerEnvFromSecrets`).
5. **For a secret synced from Key Vault,** write the platform team's `SecretProviderClass` and
   `SecretSync` requirements in the plan: the vault, the secret name and version, and the Kubernetes
   Secret to write. Don't create these from the application.
6. **For a secret generated on site,** write in the plan how it's generated and rotated, for example by
   the platform's setup and rotation scripts.
7. **Handle rotation.** A synced or rotated value reaches the cluster later. If the application must
   pick it up without a restart, read it from a mounted file each time, or watch it with
   `IOptionsMonitor` and a file-based configuration source. Otherwise, document that a restart is
   needed.
8. **Add tests** (see [Verification](#verification)).
9. **If the rulebook says Azure Local only,** remove the Key Vault provider and
   `Azure.Extensions.AspNetCore.Configuration.Secrets`, `Azure.Security.KeyVault.Secrets` and
   `Azure.Identity` if nothing else uses them, in a separate commit.

## Concept map

| Key Vault on Azure | On Azure Local | |
|---|---|---|
| `AddAzureKeyVault(vaultUri, credential)` | Environment variables from a Kubernetes Secret | No code calls Key Vault. |
| `SecretClient.GetSecretAsync(name)` | `IConfiguration[key]` | |
| Secret name `Section--Key` | Variable `Section__Key` | |
| Key Vault Secrets Provider (CSI), mounted files | Files from a mounted Kubernetes Secret | |
| Rotation polled by the provider | Polled by the extension (`rotationPollIntervalInSeconds`), or a rotation script on site | New values arrive later. |
| Certificates | `kubernetes.io/tls` Secret; the key must be exportable | |
| Keys: sign, encrypt, wrap | No equivalent offline | A gap |
| Key Vault audit logs | Kubernetes RBAC and audit on the namespace | Access to the copy isn't audited by Key Vault. |

## Configuration

| Setting | On Azure | On Azure Local |
|---|---|---|
| The vault endpoint, for example `KeyVault:Endpoint` | The vault URI | Empty |
| Each secret, for example `Section:Key` | From Key Vault | Environment variable `Section__Key`, from a Kubernetes Secret |

- Don't write secret values into the application definition, committed configuration or logs.
- The managed identity that reads Key Vault belongs to the extension on Azure Local, not to the
  application.

## Sample code

```csharp
var builder = WebApplication.CreateBuilder(args);

// Key Vault only when configured. On Azure Local the same keys come from environment variables.
var vaultEndpoint = builder.Configuration["KeyVault:Endpoint"];
if (!string.IsNullOrWhiteSpace(vaultEndpoint))
{
    builder.Configuration.AddAzureKeyVault(new Uri(vaultEndpoint), credential);
}

// Fail fast, with the setting's name, never the value.
builder.Services.AddOptions<PartnerOptions>()
    .Bind(builder.Configuration.GetSection("Partner"))
    .ValidateDataAnnotations()
    .ValidateOnStart();
```

```yaml
# Platform team, for a secret synced from Key Vault (Secret Store extension).
apiVersion: secret-sync.x-k8s.io/v1alpha1
kind: SecretSync
metadata:
  name: partner-api
spec:
  serviceAccountName: secret-sync
  secretProviderClassName: partner-api
  secretObject:
    type: Opaque
    data:
      - sourcePath: partner-api-key
        targetKey: Partner__ApiKey
```

The Order Management sample's example sync is
[key-vault-sync.yaml](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/infra/azurelocal/key-vault-sync.yaml).
Check the `SecretProviderClass` and `SecretSync` fields against the
[Secret Store extension reference](https://learn.microsoft.com/azure/azure-arc/kubernetes/secret-store-extension-reference).

## Don't

- Don't keep a Key Vault call on the Azure Local path.
- Don't read a secret from Key Vault when the environment doesn't have it.
- Don't log secret values, or put them in exception messages.
- Don't install the older Key Vault Secrets Provider extension for Arc next to the Secret Store
  extension.

## Verification

- `dotnet build` succeeds, and existing tests pass.
- Unit tests cover: with no vault endpoint, settings come from environment variables; a missing
  required secret fails at startup with its name and without its value.
- With the Azure Local configuration, no `SecretClient` or Key Vault configuration provider is created.
- No secret value is in source or committed configuration.

## Known limitations

- The extension needs workload identity on the cluster. On AKS on Azure Local this is in preview, and
  must be turned on when the cluster is created.
- Synced secrets keep working offline. New and rotated secrets wait until the link returns.
- Key operations need Key Vault itself.
- Key Vault with disconnected operations isn't covered.
