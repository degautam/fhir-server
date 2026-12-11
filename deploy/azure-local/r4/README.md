# R4 on Azure Local — Radius definition, not a deployment

`app.bicep` is separate from the unchanged Azure templates. It runs the **same R4
image** built by `build/docker/Dockerfile`; it does not build/push that image or
provision the platform. R4B, R5 and STU3 are not configured here.

## Required site-owned platform (deployment gate)

The platform team must supply and approve all of the following. No example value
is a credential or a site default. **Do not deploy until these gates are met.**

- AKS enabled by Arc on Azure Local; Radius environment; installed Radius types;
  capacity for at least two R4 replicas (each requests 0.5 CPU/1 GiB, limited to
  2 CPU/4 GiB). No autoscaler, Dapr, jobs, traffic splitting or slots is introduced.
- A pinned, locally mirrored Azure Local Recipe Pack. Bind the environment's
  default Recipes to the library's `recipes/kubernetes/kubernetes-containers.bicep`
  and `recipes/kubernetes/kubernetes-routes.bicep`. The workload intentionally
  inherits these bindings: do not bind public-cloud Recipes. Pin the **reviewed
  bytes**, not the mutable catalog branch. The task012 report records inspected
  source hashes. This application does not install or change a Recipe Pack.
- An **existing** `Radius.Data/sqlServerDatabases` resource using the library's
  SQL Server Recipe, and an **existing** `Radius.Storage/objectStorage` resource
  using its SeaweedFS Recipe. Supply their resource names; they must be in the
  selected environment/scope. There are no administrator password parameters.
- SQL Server **2025 or later**, schema-compatible, licensed, persistent storage,
  backups, database and least-privilege application login. The catalog SQL Recipe
  inspected here defaults to **2022**: that default is **not acceptable for FHIR**.
  The platform must override its pinned SQL image and enable its certificate
  issuer. Its returned `tls` must be `required`; the application rejects `optional`.
  Application/schema permissions and any schema rollout remain site-owned, not
  reasons to use the Recipe's `sa` login in the application.
- SeaweedFS HTTPS endpoint, bucket and least-privilege S3 credentials.
- Site registry accessible without Azure; mirrored R4 image available by digest,
  matching platform architecture. `siteRegistry` has no scheme or trailing slash;
  `image` must start with that registry and end with `@sha256:` plus 64 lowercase
  hex digits. No tag/latest/public registry fallback. Recipe Pack supplies the pull
  secret, registry CA and its own mirrored Recipe artifacts; do not assume public
  compiler-extension access is a runtime dependency.
- Ingress controller, exact public host, cert-manager/site CA, TLS certificate,
  DNS and certificate rotation. Recipe Pack owns ingress class/host/certificate.
  Its ingress host must match `publicHost`; the route exposes only the R4 container
  at `/`. HTTP to port8080 is internal; the external route must serve HTTPS only.
  The route Recipe emits TLS configuration but does **not** by itself guarantee
  HTTP-to-HTTPS enforcement; the site must enforce it at ingress.
- Network policies allowing only the approved ingress and kubelet probe paths to
  reach R4, and only approved site services as egress. Supply the actual immediate
  ingress peer CIDR as `ingressNetwork` (never `0.0.0.0/0`, `::/0` or a guessed
  whole-cluster range). `publicHost` restricts forwarded hosts. Site-review both
  parameters; these are not credentials. The existing middleware opt-in is
  `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`. Azure's default remains unchanged.
- Site Keycloak issuer/client/audience, directory/roles/claims compatible with
  existing FHIR/SMART authorization, projected service-account token and refresh.
  Authentication and authorization remain **enabled**; the Entra-specific SMART
  proxy is disabled, not replaced with the development identity provider.
- On-site Collector or deliberate `None`, trust mounts, synchronized/rotated
  Kubernetes Secrets and restart/rollout policy for environment-secret rotation.
  Pack `containerEnvFromSecrets` entries are optional in the inspected Recipe:
  missing Secrets must be treated as a failed **platform readiness gate**, never
  silently accepted. Application-required SQL/S3/identity settings also fail startup.
- Alerting, dashboards, logical networking and baseline isolation are platform work.
  No Azure workspace/ingestion or Network Security Perimeter is defined here.

## Exact runtime configuration contract

Do not pass a precomposed SQL connection string on this local path. Leave
`SqlServer__ConnectionString`, `KeyVault__Endpoint`, Azure storage/MI/telemetry
settings and Azure embedding endpoints unset. Do not merge an Azure environment's
settings or Secrets into this workload.

| Producer | Exact names consumed by existing application code |
|---|---|
|SQL connection named `sql`|`CONNECTION_SQL_HOST`, `CONNECTION_SQL_PORT`, `CONNECTION_SQL_DATABASE`, `CONNECTION_SQL_USERNAME`, `CONNECTION_SQL_TLS`|
|Recipe Pack `containerEnvFromSecrets`, on-site app-login Secret|`SQL_USERNAME`, `SQL_PASSWORD` (application login, not metadata's `sa`)|
|Recipe Pack `containerEnvFromSecrets`, on-site storage configuration/credential Secret|`CONNECTION_STORAGE_ENDPOINT`, `CONNECTION_STORAGE_CONTAINERNAME`, `CONNECTION_STORAGE_ACCESSKEYID`, `CONNECTION_STORAGE_SECRETACCESSKEY`|
|Recipe Pack, `oauthIssuer`/token settings|`IDENTITY_TOKEN_FILE`, `IDENTITY_CLIENT_ID`, `IDENTITY_TOKEN_ENDPOINT`|
|Recipe Pack, `otlpEndpoint`|`Telemetry__Exporter=Otlp` and `OTEL_EXPORTER_OTLP_ENDPOINT`; if no collector, deliberately select `None`|
|Recipe Pack, read-only site CA mount|`SSL_CERT_FILE`, `PGSSLROOTCERT`|
|Recipe Pack `containerEnvFromSecrets`, on-site auth configuration Secret|`FHIR_AUTHORITY`, `FHIR_AUDIENCE`, expanded into `FhirServer__Security__Authentication__Authority`/`Audience`|

All Secret values reach the container **only** via the Pack's
`containerEnvFromSecrets`. Configure the Pack with the site-owned Secret name(s);
no Secret name/value, service account, image pull secret or mount path is hard-coded
in `app.bicep`. Do not put credentials in parameters, resource properties or plain
environment values. Do not use the cloud Secret Store extension.

The `storage` portable connection declares topology but has
`disableDefaultEnvVars=true`: the catalog container Recipe can inject S3 connection
credentials via a different `connectionSecretNames`/connection-secret mechanism.
Suppress that mechanism for this workload and put **all four exact storage keys**
in its `containerEnvFromSecrets` Secret instead. Endpoint/bucket must agree with the
existing portable resource's SeaweedFS outputs. The reviewed SQL Recipe returns
only metadata (no password/secret output); pin that contract. If a replacement
Recipe emits SQL secrets, it must be reviewed before deployment, not silently added.

There are **no catalog portable resource types for telemetry or workload identity**
in the inspected library. Do not invent them. Their dependencies are the Recipe
Pack's `otlpEndpoint` and `oauthIssuer`/identity settings on **every** container,
not fake Radius connections. SQL/storage are the two real portable connections.
This realizes the earlier ports' exact configuration contract.

Kubernetes expands the two `$(FHIR_...)` aliases against `envFrom`, available
before plain `env`. Ordinary `CONNECTION_SQL_*` and Pack values are emitted
**after** plain application env by the catalog Recipe. Therefore read them directly
in the already-ported code; **never** alias them with `$(CONNECTION_SQL_HOST)`,
`$(IDENTITY_TOKEN_ENDPOINT)` or `$(OTEL_EXPORTER_OTLP_ENDPOINT)` here. Never compose
a password-bearing connection string in Radius state. No TLS validation bypass.

## Disabled features and retained behavior

- `DataStore=SqlServer`: no Cosmos provider initialization.
- ConvertData disabled, empty conversion registry list, empty OCI login/image/digest:
  no ACR application artifacts. Site registry is only for deployment images.
- VectorSearch disabled; empty embedding endpoint: no Azure OpenAI client.
- No Azure Log Analytics workspace/ingestion or perimeter resources.
- Security/authorization enabled; production environment; no development identity
  provider. Export/import/anonymization use the S3 port. Worker and SQL schema flags
  retain committed defaults; no test-only worker disabling is shipped.
- UID1654 overrides the unchanged Dockerfile's named `USER app`, with non-root,
  RuntimeDefault seccomp, no privilege escalation and all capabilities dropped.
- Both probes retain ACA's `/health/check`: initial delay20s, period10s, timeout5s,
  failure threshold6. Healthy/**Degraded** maps to200; Unhealthy to503.
  Initial storage initialization is Degraded for five minutes. These probes are
  **not** new strict dependency-readiness guarantees. The library has no startup
  probe. Production rollout must account for that existing behavior.

## Offline validation only

From the repository root, with the compiler and Radius extension already cached:

```powershell
& "$env:USERPROFILE\.rad\bin\bicep.exe" build deploy/azure-local/r4/app.bicep --no-restore --stdout
python .github/modernize/azure-local-r4-remaining-ports/012-transform-container-apps-app-service-to-aks-radius/verify-offline.py --bicep "$env:USERPROFILE\.rad\bin\bicep.exe" --catalog C:/workspaceprnew/portability-patterns-library
```

Compiler success checks syntax/type metadata, not installed environment bindings,
Recipe execution, or parameter truth. No `rad deploy`, image build/push, cluster
access, resource creation or shared-resource mutation is part of this task.
Real service wire protocols, TLS/issuer compatibility, image UID/architecture,
pod scheduling/readiness, HTTPS ingress, Secret delivery/rotation, and restart
with Azure disconnected remain **UNVERIFIED**. Task013's composed mocked hosting
integration cases are separate and have not been executed by task012.
