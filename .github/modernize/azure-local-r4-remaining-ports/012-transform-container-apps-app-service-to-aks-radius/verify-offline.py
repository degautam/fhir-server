"""Task012 static acceptance. No network, cluster, image or deployment operations."""

import argparse
import hashlib
import json
import pathlib
import re
import subprocess


ROOT = pathlib.Path(__file__).resolve().parents[4]
PLAN = ROOT / ".github/modernize/azure-local-r4-remaining-ports"
DEPLOY = ROOT / "deploy/azure-local/r4"
CHECKS = 0


def check(condition, description):
    global CHECKS
    if not condition:
        raise AssertionError(description)
    CHECKS += 1
    print(f"PASS {CHECKS:02d}: {description}")


def digest(data):
    return hashlib.sha256(data).hexdigest().upper()


def tree_digest(directory):
    files = sorted(p for p in (ROOT / directory).rglob("*") if p.is_file())
    rows = [(p.relative_to(ROOT).as_posix(), digest(p.read_bytes())) for p in files]
    return len(rows), digest(json.dumps(rows, separators=(",", ":")).encode())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bicep", required=True, type=pathlib.Path)
    parser.add_argument("--catalog", required=True, type=pathlib.Path)
    args = parser.parse_args()
    result = subprocess.run(
        [str(args.bicep), "build", str(DEPLOY / "app.bicep"), "--no-restore", "--stdout"],
        capture_output=True, text=True, check=False,
    )
    check(result.returncode == 0, f"cached-only Radius Bicep compilation (exit {result.returncode})")
    check(not result.stderr.strip(), "compiler emits no warnings or errors")
    template = json.loads(result.stdout)
    resources = template["resources"]
    check(set(resources) == {"app", "sql", "storage", "server", "route"}, "exactly five portable Radius declarations")
    check(all(r["type"].startswith("Radius.") for r in resources.values()), "no Azure platform resource in local definition")
    check(resources["sql"]["existing"] and resources["storage"]["existing"], "dependencies existing, not provisioned or mutated")
    check(resources["sql"]["type"].startswith("Radius.Data/sqlServerDatabases@"), "SQL uses catalog portable type")
    check(resources["storage"]["type"].startswith("Radius.Storage/objectStorage@"), "storage uses catalog portable type")
    server = resources["server"]["properties"]["properties"]
    container = server["containers"]["fhir"]
    check(resources["server"]["type"].startswith("Radius.Compute/containers@"), "portable container type")
    check(resources["route"]["type"].startswith("Radius.Compute/routes@"), "portable route type")
    check(set(server["connections"]) == {"sql", "storage"}, "real portable connections named sql/storage")
    check(server["connections"]["storage"]["disableDefaultEnvVars"], "S3 connection credential injection suppressed; envFrom only")
    check(server["connections"]["sql"]["source"] == "[reference('sql').id]", "SQL connection references existing resource")
    check(server["connections"]["storage"]["source"] == "[reference('storage').id]", "storage connection references existing resource")
    check(container["ports"] == {"http": {"containerPort": 8080}}, "HTTP8080 only, TLS termination site-owned")
    for kind in ("livenessProbe", "readinessProbe"):
        probe = container[kind]
        check(probe == {
            "httpGet": {"path": "/health/check", "port": 8080},
            "initialDelaySeconds": 20, "periodSeconds": 10,
            "timeoutSeconds": 5, "failureThreshold": 6,
        }, f"{kind} preserves full Azure health contract")
    security = server["platformOptions"]
    check(security["podSecurityContext"] == {
        "runAsNonRoot": True, "runAsUser": 1654,
        "seccompProfile": {"type": "RuntimeDefault"},
    }, "numeric UID1654/non-root/seccomp")
    check(security["containerSecurityContext"] == {
        "allowPrivilegeEscalation": False, "capabilities": {"drop": ["ALL"]},
    }, "no privilege escalation/capabilities")
    check(template["parameters"]["replicas"]["minValue"] == 2, "replica minimum two")
    check(container["resources"] == {
        "requests": {"cpu": "0.5", "memoryInMib": 1024},
        "limits": {"cpu": "2", "memoryInMib": 4096},
    }, "explicit CPU/memory requests and limits")
    check("defaultValue" not in template["parameters"]["image"], "image supplied, no cloud/default image")
    check("defaultValue" not in template["parameters"]["siteRegistry"], "site registry supplied, not guessed")
    check(container["image"] == "[variables('pinnedImage')]", "container cannot bypass pinned-image guard")
    check("fail(" in template["variables"]["pinnedImage"], "invalid registry/digest fails rather than falling back")
    source = (DEPLOY / "app.bicep").read_text(encoding="utf-8-sig")
    check(all(t in source for t in (
        "startsWith(image, '${siteRegistry}/')", "length(imageDigest) == 64",
        "'0123456789abcdef'", "contains(image, '@sha256:')",
    )), "guard constrains registry prefix, digest and lowercase hex")
    env = {k: v["value"] for k, v in container["env"].items()}
    expected = {
        "DOTNET_ENVIRONMENT": "Production",
        "ASPNETCORE_ENVIRONMENT": "Production",
        "ASPNETCORE_URLS": "http://+:8080",
        "ASPNETCORE_FORWARDEDHEADERS_ENABLED": "true",
        "DataStore": "SqlServer",
        "FhirServer__Security__Enabled": "true",
        "FhirServer__Security__Authorization__Enabled": "true",
        "FhirServer__Security__EnableAadSmartOnFhirProxy": "false",
        "FhirServer__Operations__ConvertData__Enabled": "false",
        "FhirServer__Operations__ConvertData__ContainerRegistryServers": "",
        "FhirServer__CoreFeatures__VectorSearch__Enabled": "false",
        "FhirServer__CoreFeatures__VectorSearch__Embedding__Endpoint": "",
    }
    check(all(env.get(k) == v for k, v in expected.items()), "disabled dependencies and retained production auth settings")
    check(all(env[f"FhirServer__ArtifactStore__OciArtifacts__0__{k}"] == "" for k in (
        "LoginServer", "ImageName", "Digest",
    )), "no ACR-backed OCI artifact")
    check(env["FhirServer__ForwardedHeaders__KnownNetworks__0"] == "[parameters('ingressNetwork')]", "site-supplied ingress trust")
    check(env["FhirServer__ForwardedHeaders__AllowedHosts__0"] == "[parameters('publicHost')]", "site-supplied forwarded host restriction")
    aliases = set(re.findall(r"\$\(([^)]+)\)", json.dumps(env)))
    check(aliases == {"FHIR_AUTHORITY", "FHIR_AUDIENCE"}, "only envFrom aliases expanded, no late connection/Pack expansion")
    required_envfrom = {
        "SQL_USERNAME", "SQL_PASSWORD", "FHIR_AUTHORITY", "FHIR_AUDIENCE",
        "CONNECTION_STORAGE_ENDPOINT", "CONNECTION_STORAGE_CONTAINERNAME",
        "CONNECTION_STORAGE_ACCESSKEYID", "CONNECTION_STORAGE_SECRETACCESSKEY",
    }
    check(not required_envfrom.intersection(env), "no credential or envFrom source shadowed by plain env")
    platform = {
        "SSL_CERT_FILE", "PGSSLROOTCERT", "IDENTITY_TOKEN_FILE",
        "IDENTITY_CLIENT_ID", "IDENTITY_TOKEN_ENDPOINT",
        "Telemetry__Exporter", "OTEL_EXPORTER_OTLP_ENDPOINT",
    }
    check(not platform.intersection(env), "identity/CA/telemetry Pack env read directly, never shadowed")
    doc = (DEPLOY / "README.md").read_text()
    check(all(k in doc for k in required_envfrom | platform), "all required runtime names documented exactly")
    overlay = json.loads((PLAN / "test-cases/testdata/configuration/host.overlays.json").read_text())
    keys = set(overlay["overlays"]["local-hosting"]["environment"]["set"])
    sqlkeys = {"CONNECTION_SQL_HOST", "CONNECTION_SQL_PORT", "CONNECTION_SQL_DATABASE", "CONNECTION_SQL_USERNAME", "CONNECTION_SQL_TLS"}
    check(keys <= set(env) | platform | required_envfrom | sqlkeys, "every frozen hosting setting has a declared producer")
    check(not any(k.startswith(("KeyVault__", "APPLICATIONINSIGHTS_", "AZURE_")) for k in env), "no Azure credential/telemetry/vault env")
    check(not any(t in source for t in (
        "Microsoft.App/", "Microsoft.Web/", "Microsoft.Insights/",
        "Microsoft.OperationalInsights/", "Microsoft.DocumentDB/",
        "Microsoft.ContainerRegistry/", "Microsoft.Network/networkSecurityPerimeters",
        "Microsoft.ManagedIdentity/", "Microsoft.KeyVault/", "Microsoft.Storage/",
        "Microsoft.Sql/", "azurecr.io", "Password=",
    )), "no prohibited cloud resources, endpoint or password string")
    route = resources["route"]["properties"]["properties"]
    check(route["kind"] == "HTTP" and route["rules"][0]["matches"] == [{"httpPath": "/"}], "one HTTP prefix route for R4 only")
    check(route["rules"][0]["destinationContainer"]["containerName"] == "fhir", "route only targets public R4 container")
    checksums = {
        "recipe-packs/azure-local.bicep": "8E17A73CDE6491510B8CC39429C386E07F901A37590A3674DD02E18F78E26396",
        "recipes/kubernetes/kubernetes-containers.bicep": "FA1FD966C8EC6C3C31294A4154CA2C1EFBEF90FC207C0D0C70D25B71A615391C",
        "recipes/kubernetes/kubernetes-routes.bicep": "9D2D81B4A6A6250B18C0AAFCE468537B272D53DA819BD2DB17548DD75884EF84",
        "recipes/sql-database/azure-local/sql-server/mssql-database.bicep": "383ADDA2678C80EDD3958C26EB703AB82955C037C39F068E76049D2FC81A1E20",
        "recipes/object-storage/azure-local/seaweedfs/seaweedfs-objectstorage.bicep": "84CCE7062020616E95CCF2F02C78FEAAD3EAA9EFFD69C5B494541EA2EC5FAB3D",
    }
    for path, expected_hash in checksums.items():
        check(digest((args.catalog / path).read_bytes()) == expected_hash, f"inspected catalog bytes: {path}")
    recipe = (args.catalog / "recipes/kubernetes/kubernetes-containers.bicep").read_text()
    check("param containerEnvFromSecrets array" in recipe and "envFrom:" in recipe, "catalog supports platform envFrom")
    check(recipe.index("// 3. Container-defined plain") < recipe.index("// 4. Ordinary connection") < recipe.index("// 5. Platform variables"), "catalog confirms late ordinary connection/Pack order")
    check("optional: true" in recipe, "optional Secret delivery documented as site readiness gate")
    pack = (args.catalog / "recipe-packs/azure-local.bicep").read_text()
    check(all(s in pack for s in ("kubernetes-containers:${tag}", "kubernetes-routes:${tag}", "otlpEndpoint", "oauthIssuer", "containerEnvFromSecrets")), "catalog bindings and real telemetry/identity Pack contracts")
    for directory, expected_tree in {
        "samples/azure-local/aks": (1, "9607EBE415752888476434EED540276DA474D97069EBB1DA97736041646454D9"),
        "samples/azure-local/k3d": (4, "5915E6185731BBF139149EA285C5A696403DDB965B653D50616B0746122A2864"),
        "samples/templates": (9, "5D4B4347EA5155FCD160304D94F66A150CC5C5AF7CD168F90D1C62C4B16DE644"),
        ".github/modernize/azure-local-r4-remaining-ports/test-cases": (35, "85B8CEDF79BE206AD231B9DE9CD5E27F1693CD5107667F86814ED49B4E475E21"),
    }.items():
        check(tree_digest(directory) == expected_tree, f"protected tree byte-identical: {directory}")
    for filename, key, expected_hash in (
        ("tasks.json", "tasks", "F2E69A81C086C6312665520B5683D6C3AB07B1CAA582B6702B0D9500000AE40E"),
        ("summary.json", "taskSummaries", "8B3BB365177FCE1EB905C0872B2E62B598B904F02D421C54F3DE875F6E516249"),
    ):
        data = json.loads((PLAN / ".metadata" / filename).read_text(encoding="utf-8-sig"))
        preserved = [v for v in data[key] if not v["id"].startswith("012-")]
        check(digest(json.dumps(preserved, sort_keys=True, separators=(",", ":"), ensure_ascii=True).encode()) == expected_hash,
              f"all non012 {filename} objects preserved including 001-011 and 013")
    for path, expected_hash in (
        ("global.json", "B60392E97318D5F619B2A61DC36CCDE229AAE0D73E2C6BD445EF7E3321B67BA2"),
        ("Directory.Packages.props", "E6C1913B07404494FB5BAA7A2DA0452F83897EC257A039F20D2CEFBB965E2E90"),
    ):
        check(digest((ROOT / path).read_bytes()) == expected_hash, f"prior011 SDK/package bytes unchanged: {path}")
    check(list(DEPLOY.glob("app.bicep")) == [DEPLOY / "app.bicep"], "separate single R4 application definition recorded")
    print(f"Offline static acceptance: {CHECKS}/{CHECKS} passed. Live platform checks UNVERIFIED.")


if __name__ == "__main__":
    main()
