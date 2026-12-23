// R4 only. Azure deployments continue using samples/templates, unchanged.
// The site binds default Recipes to the catalog Kubernetes container/route Recipes.
// Identity, telemetry, trust mounts and containerEnvFromSecrets belong to that Recipe Pack.
extension radius

@description('Existing site Radius Environment ID, with the Azure Local Recipe Pack installed.')
@minLength(1)
param environment string

param application string = 'fhir-r4'

@description('Site registry host[:port], without a scheme, repository or trailing slash.')
@minLength(1)
param siteRegistry string

@description('The shared R4 application image, mirrored to the site, pinned by SHA256 digest.')
@minLength(1)
param image string

@description('Existing portable SQL resource in this environment, backed by site SQL Server 2025+ with verified TLS.')
@minLength(1)
param sqlResourceName string

@description('Existing portable object storage resource backed by the site SeaweedFS HTTPS endpoint.')
@minLength(1)
param storageResourceName string

@description('CIDR of the actual ingress immediate peers, supplied by the site; never a public catch-all.')
@minLength(1)
param ingressNetwork string

@description('Exact public FHIR DNS host (without scheme or path), supplied by the site.')
@minLength(1)
param publicHost string

@minValue(2)
param replicas int = 2

@description('Optional address of the identity provider\'s discovery document when the server must read it from a different address than the token issuer, for example Keycloak\'s in-cluster https://<service>.<namespace>.svc.cluster.local:8443/realms/<realm>/.well-known/openid-configuration while users reach Keycloak at its public address. Empty: read it from the authority.')
param identityMetadataAddress string = ''

var imageDigest = last(split(image, '@sha256:'))
var validDigest = length(imageDigest) == 64 && empty(filter(range(0, length(imageDigest)), i => !contains('0123456789abcdef', substring(imageDigest, i, 1))))
var pinnedImage = startsWith(image, '${siteRegistry}/') && contains(image, '@sha256:') && validDigest
  ? image
  : fail('image must be in siteRegistry and pinned with a lowercase 64-hex SHA256 digest.')

resource app 'Radius.Core/applications@2025-08-01-preview' = {
  name: application
  properties: {
    environment: environment
  }
}

// Existing dependencies: no database provisioning, administrator password parameter or
// Secret resource is part of this workload definition. Their site Recipes supply metadata.
resource sql 'Radius.Data/sqlServerDatabases@2025-08-01-preview' existing = {
  name: sqlResourceName
}

resource storage 'Radius.Storage/objectStorage@2025-08-01-preview' existing = {
  name: storageResourceName
}

resource server 'Radius.Compute/containers@2025-08-01-preview' = {
  name: 'fhir-r4'
  properties: {
    environment: environment
    application: app.id
    replicas: replicas
    platformOptions: {
      podSecurityContext: {
        runAsNonRoot: true
        runAsUser: 1654
        seccompProfile: {
          type: 'RuntimeDefault'
        }
      }
      containerSecurityContext: {
        allowPrivilegeEscalation: false
        capabilities: {
          drop: [ 'ALL' ]
        }
      }
    }
    containers: {
      fhir: {
        image: pinnedImage
        ports: {
          http: {
            containerPort: 8080
          }
        }
        // Preserve the existing Azure health contract (including its initial Degraded=200
        // grace period). This is not a new strict dependency-readiness guarantee.
        livenessProbe: {
          httpGet: {
            path: '/health/check'
            port: 8080
          }
          initialDelaySeconds: 20
          periodSeconds: 10
          timeoutSeconds: 5
          failureThreshold: 6
        }
        readinessProbe: {
          httpGet: {
            path: '/health/check'
            port: 8080
          }
          initialDelaySeconds: 20
          periodSeconds: 10
          timeoutSeconds: 5
          failureThreshold: 6
        }
        env: {
          DOTNET_ENVIRONMENT: { value: 'Production' }
          ASPNETCORE_ENVIRONMENT: { value: 'Production' }
          ASPNETCORE_URLS: { value: 'http://+:8080' }
          ASPNETCORE_FORWARDEDHEADERS_ENABLED: { value: 'true' }
          FhirServer__ForwardedHeaders__KnownNetworks__0: { value: ingressNetwork }
          FhirServer__ForwardedHeaders__AllowedHosts__0: { value: publicHost }
          OTEL_SERVICE_NAME: { value: 'fhir-r4' }
          DataStore: { value: 'SqlServer' }
          FhirServer__Security__Enabled: { value: 'true' }
          FhirServer__Security__Authorization__Enabled: { value: 'true' }
          FhirServer__Security__EnableAadSmartOnFhirProxy: { value: 'false' }
          // FHIR_AUTHORITY/AUDIENCE arrive through containerEnvFromSecrets, BEFORE plain env.
          // Do not expand CONNECTION_* or Recipe Pack plain env here: those are emitted LATER.
          FhirServer__Security__Authentication__Authority: { value: '$(FHIR_AUTHORITY)' }
          FhirServer__Security__Authentication__Audience: { value: '$(FHIR_AUDIENCE)' }
          FhirServer__Security__Authentication__MetadataAddress: { value: identityMetadataAddress }
          FhirServer__Operations__ConvertData__Enabled: { value: 'false' }
          // Empty committed lists remain empty; do not merge any Azure deployment overrides.
          FhirServer__Operations__ConvertData__ContainerRegistryServers: { value: '' }
          FhirServer__ArtifactStore__OciArtifacts__0__LoginServer: { value: '' }
          FhirServer__ArtifactStore__OciArtifacts__0__ImageName: { value: '' }
          FhirServer__ArtifactStore__OciArtifacts__0__Digest: { value: '' }
          FhirServer__CoreFeatures__VectorSearch__Enabled: { value: 'false' }
          FhirServer__CoreFeatures__VectorSearch__Embedding__Endpoint: { value: '' }
          // Recipe TLS metadata is validated by the SQL provider; never overwrite it with required.
          // SQL_USERNAME/SQL_PASSWORD and S3 credentials ONLY come from containerEnvFromSecrets.
        }
        resources: {
          requests: {
            cpu: '0.5'
            memoryInMib: 1024
          }
          limits: {
            cpu: '2'
            memoryInMib: 4096
          }
        }
      }
    }
    connections: {
      sql: { source: sql.id }
      storage: {
        source: storage.id
        // The site's S3 credentials must come ONLY from containerEnvFromSecrets.
        // Container Recipe versions may also emit credentials from connection metadata.
        // The platform therefore supplies all exact STORAGE connection names in envFrom.
        disableDefaultEnvVars: true
      }
    }
  }
}

resource route 'Radius.Compute/routes@2025-08-01-preview' = {
  name: 'fhir-r4'
  properties: {
    environment: environment
    application: app.id
    kind: 'HTTP'
    rules: [
      {
        matches: [
          { httpPath: '/' }
        ]
        destinationContainer: {
          resourceId: server.id
          containerName: 'fhir'
          containerPort: server.properties.containers.fhir.ports.http.containerPort
        }
      }
    ]
  }
}
