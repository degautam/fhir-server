# Task012 — SUCCESS (approved offline acceptance)

Only012 executed. Prerequisite011 accepted as satisfied;001–011 objects and013
are preserved. No plan regeneration or branch/commit/push/stash/reset/discard
operation. No image build/push, `rad deploy`, cluster access, provisioning,
shared-resource mutation, destructive cleanup or process-name kill.
Actual first capture **2026-12-11T14:54:55.4244009+05:30** was persisted first
in `attempt-1-start.md`. Final timing checkpoint is recorded below after readback.

## Artifacts and implementation decisions

- **Definition:** `deploy/azure-local/r4/app.bicep`; exactly one separate R4
  application definition, outside every protected sample/template path.
  `Radius.Core/applications`, `Radius.Compute/containers`, `Radius.Compute/routes`,
  existing `Radius.Data/sqlServerDatabases` and `Radius.Storage/objectStorage`,
  API2025-08-01-preview. No Azure resource or administrator credential parameter.
- Platform-owned environment defaults must bind to the catalog Kubernetes container
  and route Recipes. Their exact inspected bytes are fingerprinted in
  `verify-offline.py`. No Recipe Pack or library file was changed.
- **SQL/storage:** existing portable resources, connections `sql` and `storage`.
  The local SQL Recipe returns native connection metadata, no password output.
  The application reads exact `CONNECTION_SQL_*`, `SQL_USERNAME`, `SQL_PASSWORD`.
  It validates the Recipe's TLS metadata; the definition does not fabricate
  `required` to mask an unencrypted database.
- **Secrets:** only Pack `containerEnvFromSecrets`. Storage connection automatic
  env/secret injection is disabled to prevent alternate catalog credential delivery.
  The platform's workload Secret supplies all four exact `CONNECTION_STORAGE_*`
  keys, consistent with the existing resource's endpoint/bucket; the code reads
  them directly. SQL app credentials are not Recipe administrator credentials.
  No secret value, Secret name, CA/token path or endpoint is invented.
- **Telemetry/identity:** the inspected catalog has no portable resource types
  for these. They are Pack `otlpEndpoint`/`oauthIssuer` dependencies, not invented
  connection types. Existing application code reads `Telemetry__Exporter`,
  `OTEL_EXPORTER_OTLP_ENDPOINT`, `IDENTITY_TOKEN_FILE`, `IDENTITY_CLIENT_ID`,
  `IDENTITY_TOKEN_ENDPOINT`, `SSL_CERT_FILE` directly. `PGSSLROOTCERT` also remains
  Pack-owned. OTLP or deliberate None, never Azure fallback.
- **Expansion:** only `$(FHIR_AUTHORITY)`/`$(FHIR_AUDIENCE)` aliases, from envFrom
  configuration Secret keys into the exact existing FHIR authentication settings.
  Kubernetes makes envFrom available before plain env. Ordinary connection/Pack
  variables are emitted later; no broken `$(CONNECTION_SQL_HOST)`/identity/OTLP
  expansion is used. No password-containing SQL string in Radius state.
- **Image/security:** same Dockerfile/image as Azure, parameterized site registry
  and image with no defaults; guard requires matching registry prefix and64-digit
  lowercase SHA256 digest. UID1654/non-root/RuntimeDefault, no privilege escalation,
  all capabilities dropped. Dockerfile remains byte-unchanged with `USER app`.
  At least2 replicas; each0.5CPU/1024MiB request,2CPU/4096MiB limit.
- **Ingress/forwarding:** existing production
  `ASPNETCORE_FORWARDEDHEADERS_ENABLED` gate and trusted-network/allowed-host
  settings already fulfill the requested application seam. Reused, not rewritten;
  Azure defaults and all production source stay unchanged. Local definition enables
  it with site-supplied ingress CIDR/public host. Unit tests cover opt-in/off/default,
  trusted/untrusted callers and a disallowed forwarded host.
- **Probes:** both retain ACA's `/health/check`: port8080, delay20s, period10s,
  timeout5s, failure threshold6. Production route/response writer tests prove
  Healthy/Degraded200 and Unhealthy503. The existing five-minute Degraded startup
  grace is not strict dependency readiness; no new startup probe.
- **Disabled features:** SqlServer selected; ConvertData false and empty registry/
  OCI values; VectorSearch false and empty embedding endpoint; no workspace,
  ingestion or perimeter resources. Production environment, authentication and
  authorization true, only Entra-specific SMART proxy disabled. Worker/schema
  settings retain committed defaults. No FHIR authorization behavior was changed.

## Exact validation commands and observed results

Working directory `C:\workspaceprnew\fhir-server`. Every build/test prepended the
mandated executable directory to process PATH for bare-child-dotnet:

```powershell
$env:PATH="$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" --version # actual11.0.100
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build Microsoft.Health.Fhir.sln --configuration Release --no-restore -warnaserror -v:q
```

Continuous attempt1 build iterations:

|Iteration|Result|Elapsed|
|---|---|---:|
|Before authoring focused executable tests|PASS,0warnings/errors|9.50s|
|New test compilation|FAIL,missing TestHost reference|26.54s|
|Build with normal restore (same command without `--no-restore`)|FAIL,new WebHostBuilder obsolete error|42.29s|
|After routine harness repair|PASS,0warnings/errors|7.96s|
|Final full solution|PASS,0warnings/errors|6.53s|

Root-cause repairs: add existing centrally managed `Microsoft.AspNetCore.TestHost`
reference to **R4 Web unit test project only**, then use supported HostBuilder in
the new harness. No version change, warning suppression, guard/audit relaxation,
test removal or discovery-count reduction. No test run failed.

All tests use this exact command template; the table supplies every value:

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" test --project $p --configuration Release --no-build --minimum-expected-tests $minimum --results-directory TestResults -- @filters --report-trx --report-trx-filename "012-attempt1-$suffix.trx"
```

|Alias|Exact `$p`|
|---|---|
|Web|src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj|
|API|src/Microsoft.Health.Fhir.Api.UnitTests/Microsoft.Health.Fhir.R4.Api.UnitTests.csproj|
|Core|src/Microsoft.Health.Fhir.Core.UnitTests/Microsoft.Health.Fhir.Core.UnitTests.csproj|
|Azure|src/Microsoft.Health.Fhir.Azure.UnitTests/Microsoft.Health.Fhir.Azure.UnitTests.csproj|
|SQL|src/Microsoft.Health.Fhir.SqlServer.UnitTests/Microsoft.Health.Fhir.SqlServer.UnitTests.csproj|

|Alias/suffix|minimum|Selected|Passed|Failed|Skipped|Exit|
|---|---:|---:|---:|---:|---:|---:|
|Web/hosting-initial|12|12|12|0|0|0|
|Web/Web|150|150|150|0|0|0|
|API/Api|1922|1922|1922|0|0|0|
|Core/Core|1842|1842|1842|0|0|0|
|Azure/Azure|249|249|239|0|10existing|0|
|SQL/SqlServer|1685|1685|1685|0|0|0|

Focused filters `@filters=@('--filter-trait','Category=AzureLocalHostingUnit')`;
full suites `@filters=@()`. **5848 unique selected,5838passed,0failed,10 unchanged
skips.** Standalone12 focused executions also passed, not double-counted.
All6 TRX files were read back via `UnitTestResult` outcomes (runner has no summary
counters). Existing discovery floors preserved, Web increased from138 to150.
No TC-HOST integration case or task013 category was authored/executed.

Offline infrastructure command, actual Bicep0.42.1 using cached Radius0.60:

```powershell
& "$env:USERPROFILE\.rad\bin\bicep.exe" build deploy/azure-local/r4/app.bicep --no-restore --stdout
python .github/modernize/azure-local-r4-remaining-ports/012-transform-container-apps-app-service-to-aks-radius/verify-offline.py --bicep "$env:USERPROFILE\.rad\bin\bicep.exe" --catalog C:/workspaceprnew/portability-patterns-library
```

**PASS56/56 static checks**, including compiler exit0/no diagnostics, compiled
portable resources/probes/security/env/routes/image guard; exact catalog bytes/
ordering/contracts; all frozen-hosting keys accounted for; protected-tree integrity;
all non012 task/summary objects unchanged; exact prior011 SDK/package checksums.
No network restore, cluster access, resource changes or generated ARM file.

## Review and preservation

AGENTS/CLAUDE/Copilot/security/REVIEW, all six rulebooks, hosting skill/runbook,
approved task metadata/plan, actual forwarding/health/Startup/Dockerfile/ACA state
and frozen TC-HOST/infra/config expectations consumed. No bias-patches file exists.
No production SQL/query/schema/index change or performance claim.

Protected pre-task listing and checksums are in `progress.md` and the executable
verifier. All9 template files,4k3d files,1untracked AKS file and35 frozen baseline
files remain byte-identical to task012 entry. Formal011 SQL exact MSI8 and valid
128-character password corrections remain frozen. Prior package patch versions,
timezone/collection/provider isolation fixes, Azure defaults/auth remain intact.
`global.json`/Directory.Packages.props exactly match011's protected hashes.

Metadata validation uses Python `jsonschema.Draft7Validator` against the installed
`create-modernization-plan` schemas. Composed task012 **summary schema PASS**,
including transform `goalStatus`, <=3risks/followUps and <=200-character items.
No `goalStatus` in any tasks.json entry.
The preserved whole summary has **41 unrelated historical schema findings**.
The whole tasks schema reports **13 preexisting oneOf/allOf findings** (its
additionalProperties composition rejects inherited task fields); task012 retains
the approved skill/requirements/success criteria. Those are reported, not silently
repaired by changing earlier tasks or weakening a schema. Initial whole-file
validation command failed on the historical task013 object; scoped summary
validation subsequently passed. No whole-file schema pass is claimed.

## Remaining live limitations / platform gates

No site credentials/parameter values were supplied or invented. Before deployment,
platform must supply the pinned, locally mirrored Recipe Pack and images, existing
portable resources, **SQL2025+** with verified TLS (catalog default2022 is not
acceptable), SeaweedFS, Keycloak/claims/roles, Collector or deliberate None,
CA/token mounts, app Secrets through containerEnvFromSecrets, registry pulls,
ingress DNS/certificates/TLS-only enforcement, capacity/persistence/backups and
network policies. Pack Secrets are optional in the catalog: require readiness
checks rather than accepting missing Secret delivery.

Image numeric UID/architecture/startup, actual Recipe resolution/execution,
Secret/mount delivery/rotation, pods/replicas/scheduling, wire protocols/login/
site-CA TLS, external HTTPS links/auth, Azure deployed twin and disconnected pod
restart all remain **UNVERIFIED**. Focused HTTP unit harnesses use real middleware/
options and health route, with dependency-check/metrics substitutes; they are not
full-host authorization or service-wire acceptance. Task013 owns the composed
mocked hosting/FHIR/auth/no-Azure regression, and is **pending/unstarted**.

## Exact changed files (task012 only)

1. `deploy/azure-local/r4/app.bicep` — added.
2. `deploy/azure-local/r4/bicepconfig.json` — added, cached compiler extension config.
3. `deploy/azure-local/r4/README.md` — added, mapping/prerequisites/live limits.
4. `src/Microsoft.Health.Fhir.R4.Web.UnitTests/AzureLocalHostingTests.cs` — added12cases.
5. `src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj` — TestHost reference only.
6. `.github/modernize/azure-local-r4-remaining-ports/.metadata/tasks.json` — only012status/summary.
7. `.github/modernize/azure-local-r4-remaining-ports/.metadata/summary.json` — only012entry.
8. `.github/modernize/azure-local-r4-remaining-ports/plan.md` —012Execution Timeline only.
9. `.github/modernize/azure-local-r4-remaining-ports/012-transform-container-apps-app-service-to-aks-radius/attempt-1-start.md` — added.
10. `.github/modernize/azure-local-r4-remaining-ports/012-transform-container-apps-app-service-to-aks-radius/progress.md` — added.
11. `.github/modernize/azure-local-r4-remaining-ports/012-transform-container-apps-app-service-to-aks-radius/verify-offline.py` — added.
12. `.github/modernize/azure-local-r4-remaining-ports/012-transform-container-apps-app-service-to-aks-radius/verification-summary.md` — this report.
13. `.github/modernize/azure-local-r4-remaining-ports/012-transform-container-apps-app-service-to-aks-radius/attempt-1-timing.json` — final timing record.

Generated test evidence (not source changes):
`TestResults/012-attempt1-hosting-initial.trx`,
`TestResults/012-attempt1-Web.trx`, `TestResults/012-attempt1-Api.trx`,
`TestResults/012-attempt1-Core.trx`, `TestResults/012-attempt1-Azure.trx`,
`TestResults/012-attempt1-SqlServer.trx`.

## Timing

Attempt1 actual start **2026-12-11T14:54:55.4244009+05:30**.
Actual finish after report/TRX/schema/integrity readback:
**2026-12-11T15:09:49.5809366+05:30**. Wall-clock **00:14:54.1565357
(894.1565357s)**; cumulative012 **894.1565357s**. Machine timing artifact:
`attempt-1-timing.json`. One continuous attempt includes routine build/schema-helper
repairs; no separate retry/inter-attempt gap or invented active duration.
Only final timing/status serialization/readback follows this checkpoint.
Prior009 cumulative4029.1653955s/attempt3 uncertainty,0101170.6890595s,
011attempt1346.7834407s/attempt21105.0285330s/cumulative1451.8119737s
remain untouched. Stop after012;013 not started.
