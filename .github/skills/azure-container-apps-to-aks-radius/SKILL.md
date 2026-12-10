---
name: azure-container-apps-to-aks-radius
description: Move a .NET web application or API hosted on Azure Container Apps or Azure App Service to AKS enabled by Azure Arc on Azure Local, deployed with a Radius application definition (app.bicep) that uses Radius.Compute/containers and Radius.Compute/routes with the library's Kubernetes container and route Recipes, connections to portable resource types, health probes, a numeric non-root user, forwarded headers behind ingress TLS and images pinned from the in-cluster registry.
---

# Azure Container Apps and App Service to AKS with Radius on Azure Local

Azure Container Apps and App Service aren't available on Azure Local. On Azure Local the same container
image runs on AKS enabled by Azure Arc, in the site's cluster. A Radius application definition
declares the containers, the routes users reach and the resources each container connects to. The
platform's Recipe Pack decides how they run: identity, image pulls, ingress and certificates.

This is a deployment skill, not an SDK swap. The application code changes little: health endpoints,
forwarded headers, and reading its settings from the values the platform gives it. The library's
approach still applies: one image and one application definition, with what differs per platform in
the Recipe Pack.

| | |
|---|---|
| Guide | [Azure Container Apps and App Service → Azure Local](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/container-apps/README.md) |
| Alternative | [AKS enabled by Azure Arc](https://learn.microsoft.com/azure/aks/aksarc/aks-overview) with the library's container and route Recipes |
| Recipes | [`Radius.Compute/containers` on Kubernetes](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/kubernetes/kubernetes-containers.bicep), [`Radius.Compute/routes` on Kubernetes](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/kubernetes/kubernetes-routes.bicep) |
| Portability class | `protocol-compatible` |
| Status | Draft. Based on the library's samples; not yet validated by a customer port. |

## When to use

Use this skill when the rulebook maps an Azure Container App or an App Service web app to AKS on Azure
Local with Radius, and the application is a .NET web application, API or background service on Linux.

Don't use it for the backing services the application calls (databases, queues, storage, Key Vault,
identity). Each has its own guide and skill. Don't use it for Container Apps jobs or WebJobs, Dapr, or
Windows-only (.NET Framework) applications. Record these as gaps instead.

## Inputs from the rulebook

- The services to move, and for each: image or source project, port, replicas, and whether users reach
  it from outside the cluster.
- The resources each service connects to, as portable Resource Types, and each connection's name.
- Whether Azure keeps its current Container Apps or App Service deployment, or also deploys the Radius
  definition (as the library's sample does on AKS in Azure). Removing the Azure deployment is only for
  "Azure Local only".

## What carries over

- The container image, built from the same Dockerfile.
- Settings as environment variables, as App Service application settings and Container Apps
  environment variables are, so the configuration code doesn't change.
- Health checks: the path App Service health check or Container Apps probes use becomes the readiness
  probe.
- HTTPS at the edge and HTTP to the container, with forwarded headers.

## Steps

1. **List the hosting configuration.** For each Container App or web app, record: image or build,
   target port (`targetPort`, `WEBSITES_PORT`), ingress (external, internal, none), environment
   variables and app settings, secrets (`secretref:`, Key Vault references), managed identity, minimum
   and maximum replicas and scale rules, probes or health check path, volume mounts, custom domains and
   certificates, Dapr, revisions and slots. Each item maps with [Hosting map](#hosting-map).
2. **Containerize if needed.** An App Service app deployed as code needs a Dockerfile: a multi-stage
   build from `mcr.microsoft.com/dotnet/sdk` to `mcr.microsoft.com/dotnet/aspnet`, with exact tags, as
   in the sample's [Dockerfile.api](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/docker/Dockerfile.api).
   .NET 8 and later images listen on port 8080.
3. **Run as a numeric non-root user.** The container Recipe sets `runAsNonRoot: true`, which Kubernetes
   can only check against a numeric user. The .NET images name theirs `app` (UID 1654). End the
   Dockerfile with `USER $APP_UID`, or set the UID in the definition with
   `platformOptions.podSecurityContext` (`runAsNonRoot`, `runAsUser: 1654`, `seccompProfile`).
4. **Expose health endpoints.** A liveness endpoint that answers while the process runs, and a readiness
   endpoint that checks the dependencies the service can't work without. The sample uses `/healthz` and
   `/healthz/ready` with tagged health checks.
5. **Honor forwarded headers.** The site's ingress terminates TLS and sends HTTP to the container. Set
   `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` in the container's environment, or call
   `UseForwardedHeaders` with `XForwardedFor | XForwardedProto` and the ingress as a known proxy, so the
   application builds its links and redirects with the public scheme and host. See
   [Configure ASP.NET Core to work with proxy servers and load balancers](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer).
6. **Declare the backing resources** in `app.bicep` as portable Resource Types, not Azure resources:
   `Radius.Data/sqlServerDatabases`, `Radius.Data/postgreSqlDatabases`, `Radius.Storage/objectStorage`,
   `Portability.Messaging/messageQueues`, `Radius.Security/secrets`. Remove `Microsoft.App/*` and
   `Microsoft.Web/*` resources from the definition.
7. **Declare one `Radius.Compute/containers` resource per service:** image (a parameter), ports,
   `readinessProbe` and `livenessProbe`, `env`, `resources` (`cpu`, `memoryInMib`), `replicas` and
   `connections`. Use at least two replicas for a service that must keep serving while a node is
   drained.
8. **Compose settings from the connections.** Each connection gives the container
   `CONNECTION_<NAME>_<PROPERTY>` variables. Read them in code, or map them to the application's own
   settings in `env` (see [Configuration](#configuration)). Pass a service's address to its callers
   from the definition, as `<resource>.properties.hosts.<container>`.
9. **Declare a `Radius.Compute/routes` resource** for each service users reach, with `kind: 'HTTP'`
   and `httpPath` prefixes. A service without a route stays inside the cluster. The ingress class, host
   name and TLS certificate come from the Recipe Pack.
10. **Build images outside the cluster and pin them.** Build with `docker` or `podman`, or
    `az acr build`, and push to the cloud registry. The ACR connected registry syncs them into the
    cluster, so a restarted pod finds its image while the link to Azure is down. Pass each image to the
    definition by digest (`<in-cluster registry>/<repository>@sha256:...`), never `latest`. Wait until
    the connected registry holds the digest before deploying.
11. **Leave platform settings to the Recipe Pack:** service account and identity, image pull secret,
    site CA, telemetry exporter, ingress and certificates. The application definition doesn't name them.
12. **Deploy** with `rad deploy app.bicep -e <environment> -p <parameters>`. Use the same parameters for
    every environment.
13. **If the rulebook says Azure Local only,** remove the Container Apps or App Service infrastructure
    code, in a separate commit.

## Hosting map

| Container Apps / App Service | On AKS with Radius | Notes |
|---|---|---|
| Container App, web app | `Radius.Compute/containers` | A Deployment and a Service per container, from the container Recipe |
| Container Apps environment, App Service plan | AKS cluster, Radius Environment and Recipe Pack | Platform team |
| External ingress | `Radius.Compute/routes` | An Ingress for the site's ingress class. Path prefix only. |
| Internal ingress | A container with no route | Callers use `<resource>.properties.hosts.<container>` |
| `targetPort`, `WEBSITES_PORT` | `ports.<name>.containerPort` | |
| Custom domain, managed certificate | Host names and TLS Secret from the Recipe Pack, issued by cert-manager from the site CA | Platform team |
| Environment variables, app settings | `env` | |
| Secrets, `secretref:`, Key Vault references | Connections, `Radius.Security/secrets`, Secrets from the Recipe Pack (`containerEnvFromSecrets`) | See the [Key Vault guide](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/key-vault/README.md) |
| Managed identity | A service account per container and a token for the on-site identity provider | See the [workload identity guide](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/workload-identity/README.md) |
| Probes, health check path | `readinessProbe`, `livenessProbe` (`httpGet`, `tcpSocket`, `exec`) | No startup probe in the Recipe: use `initialDelaySeconds` |
| Minimum and maximum replicas, scale rules | `replicas` | No scale to zero. A Horizontal Pod Autoscaler is outside the Recipe. |
| Revisions, traffic splitting, deployment slots | Kubernetes rolling update | No equivalent |
| Volume mounts | `volumes` (`persistentVolume`, `secretName`, `emptyDir`) and `volumeMounts` | Storage classes are the site's |
| Registry pull with managed identity | In-cluster connected registry, image pull secret from the Recipe Pack | |
| Log streaming, Application Insights | OpenTelemetry to the on-site collector | See [application-insights-to-opentelemetry-otlp](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/application-insights/skills/application-insights-to-opentelemetry-otlp/SKILL.md) |
| Dapr | Not supported by the library's container Recipe | |

## Configuration

The container gets these values. `<NAME>` is the connection name in the application definition, in
upper case.

| Variable | Value | From |
|---|---|---|
| `CONNECTION_<NAME>_<PROPERTY>` | The connected resource's values, such as host, port and database | The connected resource's Recipe |
| `CONNECTION_<NAME>_<KEY>` | Credentials for the connection | The Recipe's secrets, or a Secret the Recipe Pack names for that Resource Type |
| `IDENTITY_TOKEN_FILE`, `IDENTITY_CLIENT_ID`, `IDENTITY_TOKEN_ENDPOINT` | Where the workload's token is and where to exchange it | Azure Local Recipe Pack |
| `SSL_CERT_FILE`, `PGSSLROOTCERT` | Site CA bundle | Azure Local Recipe Pack, when the site has a CA |
| `Telemetry__Exporter`, `OTEL_EXPORTER_OTLP_ENDPOINT` | Where telemetry goes | Recipe Pack |
| `TLS_CERT_FILE`, `TLS_KEY_FILE` | The service's own certificate, for a port named `https` | Container Recipe, when the Recipe Pack sets a certificate issuer |
| Keys of `containerEnvFromSecrets` Secrets | Per-service credentials, such as a database password | Recipe Pack |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `true` | Application definition |
| `OTEL_SERVICE_NAME`, `DOTNET_ENVIRONMENT` | The service's name, `Production` | Application definition |

- Map values to the application's own settings with Kubernetes `$(VAR)` expansion in `env`, for
  example `ConnectionStrings__Default: { value: '...;Password=$(CONNECTION_DB_PASSWORD)' }` when the
  connection's Recipe returns the password as a secret. The secret value then never passes through
  Radius state in plain text.
- Kubernetes expands `$(VAR)` only against variables defined before it. The container Recipe emits the
  container's own secret variables and connection secret variables first, then the container's plain
  `env` values, then ordinary connection values and Recipe Pack variables. Variables from Secrets
  injected with `envFrom` (Recipe Pack Secrets, and connection Secrets) are also defined before `env`.
  A `$(VAR)` that refers to an ordinary connection value or a Recipe Pack variable stays as literal
  text. Read those in code instead.
  See [Define dependent environment variables](https://kubernetes.io/docs/tasks/inject-data-application/define-interdependent-environment-variables/).
- `ASPNETCORE_FORWARDEDHEADERS_ENABLED` accepts forwarded headers from any caller. Use it only when
  network policies let only the ingress controller reach the container. Otherwise, configure
  `KnownProxies` or `KnownNetworks`.
- Don't hard-code a host, password or registry. Don't disable certificate validation.

## Sample code

From the Order Management sample's
[app.bicep](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/deploy/app.bicep), shortened:

```bicep
extension radius

param environment string
param application string = 'app'
param apiImage string // <in-cluster registry>/<repository>@sha256:...
param sqlAdminUsername string = 'appadmin'
@secure()
param sqlAdminPassword string

resource app 'Radius.Core/applications@2025-08-01-preview' = {
  name: application
  properties: { environment: environment }
}

resource database 'Radius.Data/sqlServerDatabases@2025-08-01-preview' = {
  name: 'appdb'
  properties: { environment: environment, application: app.id, database: 'appdb', username: sqlAdminUsername, password: sqlAdminPassword }
}

resource api 'Radius.Compute/containers@2025-08-01-preview' = {
  name: 'api'
  properties: {
    environment: environment
    application: app.id
    replicas: 2
    containers: {
      api: {
        image: apiImage
        ports: { http: { containerPort: 8080 } }
        readinessProbe: { httpGet: { port: 8080, path: '/healthz/ready' }, periodSeconds: 10 }
        livenessProbe: { httpGet: { port: 8080, path: '/healthz' }, initialDelaySeconds: 15, periodSeconds: 20 }
        env: {
          OTEL_SERVICE_NAME: { value: 'api' }
          ASPNETCORE_FORWARDEDHEADERS_ENABLED: { value: 'true' }
        }
        resources: {
          requests: { cpu: '0.05', memoryInMib: 160 }
          limits: { cpu: '0.5', memoryInMib: 384 }
        }
      }
    }
    connections: {
      sql: { source: database.id } // CONNECTION_SQL_HOST, CONNECTION_SQL_PORT, CONNECTION_SQL_DATABASE, ...
    }
  }
}

// The only public entry point. Ingress class, host name and certificate come from the Recipe Pack.
resource web 'Radius.Compute/routes@2025-08-01-preview' = {
  name: 'web'
  properties: {
    environment: environment
    application: app.id
    kind: 'HTTP'
    rules: [
      {
        matches: [ { httpPath: '/' } ]
        destinationContainer: {
          resourceId: api.id
          containerName: 'api'
          containerPort: api.properties.containers.api.ports.http.containerPort
        }
      }
    ]
  }
}
```

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0.404 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/App.Api/App.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0.15 AS runtime
WORKDIR /app
COPY --from=build /app ./
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "App.Api.dll"]
```

```csharp
// Liveness: the process answers. Readiness: the dependencies it can't work without are reachable.
app.MapHealthChecks("/healthz", new() { Predicate = check => check.Tags.Contains("live") });
app.MapHealthChecks("/healthz/ready", new() { Predicate = check => check.Tags.Contains("ready") });
```

The sample's deploy script,
[scripts/deploy/azurelocal.ps1](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/scripts/deploy/azurelocal.ps1),
builds the images, waits for the connected registry to sync them, and passes them by digest.

## Don't

- Don't put `Microsoft.App/*`, `Microsoft.Web/*` or other Azure resources in the Radius application
  definition.
- Don't name a service account, image pull secret, ingress class, host name or certificate in the
  application definition. They are the Recipe Pack's.
- Don't deploy an image by a moving tag such as `latest`, or pull from a registry outside the site.
- Don't build images in the cluster.
- Don't run as root, or as a named user Kubernetes can't verify as non-root.
- Don't put secret values in plain `env` values. Reference them with `$(VAR)`, or read them in code.
- Don't publish a route for a service that only other services call.

## Verification

- The image builds, and its user is numeric: `docker image inspect --format '{{.Config.User}}' <image>`.
- The container starts with `docker run --user 1654`, and the health endpoints answer on port 8080.
- `dotnet build` succeeds, and existing tests pass.
- The application definition compiles with `bicep build`, using the repository's `bicepconfig.json`
  for the Radius extensions.
- After `rad deploy`, every pod is Running and Ready, and each service has the replicas it declares.
- The route answers over HTTPS on the site's host, and redirects and generated links use `https` and
  the public host.
- No secret value appears in plain text in the application definition or the Deployment's `env`.
- Delete a pod while the site is disconnected from Azure. It restarts from the in-cluster registry.
- Report any of these as unverified if no cluster or container runtime is available.

## Known limitations

- The Container Apps and App Service guide is pending in the library.
- No revisions, traffic splitting or deployment slots. Kubernetes rolling updates replace them.
- No scale to zero or built-in HTTP scaling rules: a fixed replica count, or a Horizontal Pod
  Autoscaler the platform team adds. Capacity is the site's.
- No availability zones. Availability depends on the cluster's nodes and the site.
- The container Recipe has no startup probe and no Dapr support. Routes match path prefixes only;
  header, method and query matches are left out.
- Container Apps jobs, WebJobs and Windows-only applications aren't covered by the library.
- Azure Container Apps on Azure Arc-enabled Kubernetes wasn't evaluated by the library.
