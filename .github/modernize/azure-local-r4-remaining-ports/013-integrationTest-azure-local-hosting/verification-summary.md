# Task013 — SUCCESS under approved offline/mocked acceptance

Task013 completes the approved existing plan without reexecuting successful
migration tasks. Tasks001–012 remain SUCCESS, their task objects unchanged.
Nine frozen TC-HOST cases have nine independently executed Facts, all passing.
No production code, dependency, committed Azure default, protected sample/template
or frozen testdata changed. No deployment/image/cluster/resource or VCS mutation.
All edits remain uncommitted on supplied branch `users/degautam/azure-local-port`.

Actual first capture **2026-12-11T15:11:45.0068137+05:30** was persisted FIRST
in attempt-1-start.md. One continuous attempt includes every diagnostic, repair,
validation and report interval; final end/totals are recorded below after readback.

## Contract, implementation and runtime execution evidence

AGENTS read FIRST; CLAUDE/Copilot/security instructions, all6rulebooks, approved
plan/task013 metadata, hosting runbook/project skill, complete verify-test-baseline,
frozen infra decision table and all TC-HOST references consumed.
[Nine-case mapping/trigger audit](post-migration-plan.md) saved before generation.
No re-freeze required; formal011 exact MSI8 and valid128character fixture retained.
All16infra rows remain mocked; no credential guessed or live requirement invented.

Production `Program.CreateWebHostBuilder`/`Startup` via TestServer retains real
environment composition, configuration/DI/binding/validation, middleware, JWT bearer,
RBAC/SMART and health result mapping. Per-case hosts, issuer keys, temporary synthetic
token/CA files, environment and clock are isolated/restored, including failure paths.
Loader now follows existing `baseFile#overlay` references recursively; no new
fixture or test expectation. No guards, counts, discovery, security or warnings weakened.

|Frozen case / exact method|Trigger and observed result|Actual dependency mode|
|---|---|---|
|TC-HOST-001 / TcHost001_AnonymousProbes|Anonymous production `/health/check`200 on Local and Azure twin; description present, no WWW-Authenticate|Mock SQL connectivity query/status reporter; production health checks/mapping|
|TC-HOST-002 / TcHost002_ForwardedOrigin|Real SMART HTTP via SendAsync; legacy-trust/trusted-network produce https public-host introspection link; untrusted and explicit disabled-gate control produce http://localhost and no public-host value|Mock issuer/discovery/JWKS/Collector; real forwarding middleware/config|
|TC-HOST-003 / TcHost003_DisabledFeatures|Build/resolve all local selections; exact disabled/auth config, no registered Cosmos/embedding service,0conversion registries/OCI login servers; Keycloak credential/provider exact types|Mock external boundaries only; real provider selection and construction observation|
|TC-HOST-004 / TcHost004_RestartAndAuthorization|Two cold host lifetimes: each metadata200 CapabilityStatement4.0.1, read200 exact patient/meta/ETag/media type; anonymous401, valid no-role403; startup/request/shutdown tripwires clean|Mock issuer/JWKS, OTLP transport, mounted files, SQL/store/search/workers; real auth/authz and local selections|
|TC-HOST-005 / TcHost005_RuntimeImage|Last Dockerfile stage retains USER app/EXPOSE8080/entrypoint/ASPNETCORE_URLS; no root/0 user|Mock deployment row: static file only, not image execution|
|TC-HOST-006 / TcHost006_ProtectedTrees|All9template bytes equal immutable001 snapshot; complete9/4/1 template/k3d/AKS file sets/checksums equal012record|Mock deployment row: file SHA256/listings, equivalent content comparison without terminal git|
|TC-HOST-007 / TcHost007_PortableDefinition|Single recorded R4 definition; portable container/route and SQL/storage, probes8080/health/check, numericUID1654, digest parameter guard, exact env producers/Secret contract|Mock Radius row: static source only; separate CLI compile below|
|TC-HOST-008 / TcHost008_UnhealthyProbe|Actual production StorageInitializedHealthCheck after6minute virtual-clock shift:503 with named Unhealthy entry, no challenge, Local+Azure; clock restored|Mock SQL connectivity/status only; production initialization check/result mapping|
|TC-HOST-009 / TcHost009_NoCloudOrSecrets|Every frozen forbidden substring absent, no Password= or base64-like40+character secret pattern|Mock deployment row: static source only|

In final runs, zero forbidden Azure/Entra/IMDS requests, zero real HTTP requests
attributable to host, zero SQL opens, zero Vault/Blob-initializer calls, zero
Azure.Identity credential constructions/events and zero observed disabled-client
constructions. Only allowed mock issuer/Collector traffic. Token endpoint success
fixture wired; no token exchange requested by these read-only paths (asserted0).
TC004 retains production S3 registrations; no Blob initializer registration.
Construction seams inspect registered client services/absence plus HTTP tripwires;
they are not universal CLR allocation instrumentation. ACR token implementation is
HTTP-based (no separate Azure registry SDK client); no ACR request/token acquisition
occurs with conversion/artifacts disabled.

Frozen `TaskHosting=false` and existing SQL hosted-service substitutions remain:
SQL/schema workers are constructed then not started; non-SQL hosted services run
through normal Start/Stop/Dispose. This is not a claim of real job polling, SQL
schema execution or cluster/background-service acceptance. Initial storage
Degraded=200 grace remains the existing contract, not strict readiness.

## Exact validation commands and counts

Working directory `C:\workspaceprnew\fhir-server`. Every explicit build/test uses:

```powershell
$env:PATH="$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" --version #11.0.100
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build Microsoft.Health.Fhir.sln --configuration Release --no-restore -warnaserror
```

Final build adds `-v:q` only. No global.json/guard/audit/warning exemption.
Initial required complete build **PASS107.90s**,0warnings/errors, completed
15:16:55.4495296+05:30, BEFORE writing executable tests.

|Continuous-attempt build iteration|Result|MSBuild elapsed|
|---|---|---:|
|Pre-authoring|PASS0warnings/errors|107.90s|
|New tests first compile|FAIL3StyleCop parameter formatting errors|35.29s|
|Formatting repaired|PASS0warnings/errors|9.63s|
|Transport repair compile|FAIL1SA1515 blank-line error|25.95s|
|Blank-line repaired|PASS0warnings/errors|9.61s|
|SQL connectivity mock repaired|PASS0warnings/errors|8.59s|
|Final full solution,15:32:20.1985422+05:30 start|PASS0warnings/errors|5.85s|

Every test command uses this exact template; table gives all substituted values:

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" test --project $p --configuration Release --no-build --minimum-expected-tests $minimum --results-directory TestResults -- @filters --report-trx --report-trx-filename "013-attempt1-$suffix.trx"
```

|Alias|Exact `$p`|
|---|---|
|Integration|test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj|
|Web|src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj|
|Api|src/Microsoft.Health.Fhir.Api.UnitTests/Microsoft.Health.Fhir.R4.Api.UnitTests.csproj|
|Core|src/Microsoft.Health.Fhir.Core.UnitTests/Microsoft.Health.Fhir.Core.UnitTests.csproj|
|Azure|src/Microsoft.Health.Fhir.Azure.UnitTests/Microsoft.Health.Fhir.Azure.UnitTests.csproj|
|SqlServer|src/Microsoft.Health.Fhir.SqlServer.UnitTests/Microsoft.Health.Fhir.SqlServer.UnitTests.csproj|
|R4Core(additional regression)|src/Microsoft.Health.Fhir.R4.Core.UnitTests/Microsoft.Health.Fhir.R4.Core.UnitTests.csproj|

|Alias / suffix|minimum|Selected|Passed|Failed|Skipped|Exit|
|---|---:|---:|---:|---:|---:|---:|
|Integration / hosting-initial|9|9|4|5|0|2|
|Integration / hosting-repair1|9|9|7|2|0|2|
|Integration / hosting-repair2|9|9|9|0|0|0|
|Integration / TelemetryOtlp|11|11|11|0|0|0|
|Integration / KeycloakAuthentication|14|14|14|0|0|0|
|Integration / ServiceCredentials|11|11|11|0|0|0|
|Integration / S3ObjectStorage|18|18|18|0|0|0|
|Integration / SqlServerContainer|10|10|10|0|0|0|
|Integration / AzureLocalHosting|9|9|9|0|0|0|
|Integration / SecretsConfiguration|43|43|43|0|0|0|
|Integration / combined|116|116|116|0|0|0|
|Web / Web|150|150|150|0|0|0|
|Api / Api|1922|1922|1922|0|0|0|
|Core / Core|1842|1842|1842|0|0|0|
|Azure / Azure|249|249|239|0|10existing|0|
|SqlServer / SqlServer|1685|1685|1685|0|0|0|
|R4Core / R4Core|2409|2409|2408|0|1existing version-specific|0|

Focused hosting filters: `@filters=@('--filter-trait','Category=AzureLocalHosting')`.
Each category row: `@filters=@('--filter-trait',"Category=$suffix")`.
Full unit rows: `@filters=@()`.
Combined uses these exact OR arguments (separate switches, never a weakened filter):

```powershell
--filter-trait 'Category=TelemetryOtlp' --filter-trait 'Category=KeycloakAuthentication' --filter-trait 'Category=ServiceCredentials' --filter-trait 'Category=S3ObjectStorage' --filter-trait 'Category=SqlServerContainer' --filter-trait 'Category=AzureLocalHosting' --filter-trait 'Category=SecretsConfiguration'
```

Required five unit suites: **5848selected/5838passed/0failed/10unchanged skips**.
All7integration categories: **116selected/116passed/0failed/0skipped**, individually
and in one process. Nine executed hosting methods =9frozen TC-HOST cases.
Six port sections71methods expand to73runtime rows;43Secrets =116.
Additional R4Core **2409selected/2408passed/0failed/1existing skip**.
Final unique total including extra R4Core: **8373selected/8362passed/0failed/
11existing skips**. Focused/combined repeated executions not double-counted.
All14final TRXs independently read back by verify-evidence.py.

### Routine root-cause repairs (earlier failures never erased)

1. Nested existing frozen overlay refs were unsupported by the old test loader.
   Added recursive `baseFile#overlay` traversal, preserving old base-file behavior.
2. Named IHttpClientFactory mocking alone missed shutdown-time OTLP log transport.
   First run caught POST to synthetic `otel-collector.baseline.test/v1/logs`:
   **an unintended real network attempt**, not ignored/attributed to runner.
   Wired public `OtlpExporterOptions.HttpClientFactory` transport seam as well.
   Production exporter/endpoints/protocol unchanged; final startup/request/shutdown
   tripwires clean. No Azure request occurred. Earlier failure retained.
3. First health run503 had production StorageInitializedHealthCheck Degraded
   (correct) but DataStoreHealthCheck Unhealthy due to the unconfigured mock SQL
   connection builder (null connection). Mocked **only external SQL connectivity**
   factory through HealthCheckServiceOptions; production initialization/behavior
   checks and200/503mapping unchanged. Did not relax the frozen200expectation.
4. New-test doc assertion incorrectly searched "SQL2025" instead of the existing
   "SQL Server **2025 or later**"; corrected harness text to actual required
   prerequisite. StyleCop formatting fixed, no analyzer suppressions.

The mandatory build wrapper reported86/86PASS130.73s but exposes no executable/
strict-warning provenance; not substituted for the explicit required build.
Test wrapper ran stale Debug128/128 despite structured counters0; not counted as
current Release evidence. CVE tool fetch failed **UNVERIFIED**; no dependency
added/changed. Dependency-management KB search returned only opposite-direction
identity/PostgreSQL guides; no suitable KB applied. No vulnerable-package rewrite.
Consistency tool supplied empty diff, not automated evidence; manual scoped review
of the two test-code edits found0critical/major/minor behavior regressions.
Completeness guidelines followed by actual appmod-search-file searches:
local deployment cloud/secret pattern hits only README's required-unset KeyVault
name and bicepconfig's cached compiler-extension registry, not runtime resources.
Hosting source search confirms9TC methods/no skips/no credential/TLS bypass.
Azure paths are intentionally retained by binding plan, not mass-deleted.

## Offline definition/security validation and preservation

```powershell
& "$env:USERPROFILE\.rad\bin\bicep.exe" build deploy/azure-local/r4/app.bicep --no-restore --stdout
python .github/modernize/azure-local-r4-remaining-ports/012-transform-container-apps-app-service-to-aks-radius/verify-offline.py --bicep "$env:USERPROFILE\.rad\bin\bicep.exe" --catalog C:/workspaceprnew/portability-patterns-library
python .github/modernize/azure-local-r4-remaining-ports/013-integrationTest-azure-local-hosting/verify-evidence.py
```

Cached Bicep0.42.1/Radius0.60 **PASS,no diagnostics**;012verifier freshly
**56/56PASS** before metadata finalization. No download/restore/deployment.
Includes portable types, existing SQL/storage, exact config producers, Secret
delivery/order, numericUID1654/security/probes/image digest guard, catalog hashes,
protected trees and prior SDK/package hashes. Definition/compiler-config/README
remain byte-identical throughout013; current metadata/TRXs/summary are separately
verified by013verifier. The old012verifier is not rewritten to accept013metadata.

All35frozen baseline files SHA256 tree:
`85B8CEDF79BE206AD231B9DE9CD5E27F1693CD5107667F86814ED49B4E475E21`.
All9templates/4k3d/1untrackedAKS files and listings unchanged. global.json and
Directory.Packages.props retain012hashes, including NewtonsoftJson11.0.1/
Bcl.Cryptography10.0.16. Prior timezone/collection/provider isolation edits
untouched and freshly regression-tested. No production SQL/query/schema/index edits.
All001–012 task objects have unchanged pre013 semantic fingerprint:
`EC1CE722F287D1EB4D4A91729A42D81EF7AA31D347B8B6BE9F79D7FFB69681CB`.

### Whole summary schema repair, with historical evidence retained

User requires a **schema-valid entire `.metadata/summary.json`**, not a scoped
pass. Original file had41findings: missing013goalStatus and historical overlong/
too-many risk/follow-up entries; missing transform entries002/004/006/008 also
prevented complete13task consolidation. Moved original file intact to
`summary-before013.json`; its non013fingerprint remains
`427E0F975AB62EE6A6EC0E9104DB1ADB0C026212E48C59401B4CE5E3CF0B0AE9`.
Consolidated current summary preserves every prior baseline/integration goal/count,
adds four existing-success transform summaries, and condenses historical prose into
schema limits with archive/report links. Historical risks aren't silently erased;
obsolete "stop before013" follow-ups are history, not current disposition.
All previous tasks/statuses/taskSummary timestamps and source reports remain intact.
This explicit final-summary normalization is not reexecution of migration tasks.

**WHOLE summary Draft7 schema PASS,0findings,13entries**, against unchanged
installed `skills/create-modernization-plan/summary-schema.json`.
No goalStatus in tasks.json. Historic tasks-schema composition issue isn't
weakened or claimed fixed. Summary/progress generated for session
61ffffa9-6339-444b-a16b-39a04708c6b7; no KB guide selected.

## Overall available status

|Task|Available status|
|---|---|
|001 baseline|SUCCESS,preserved frozen71case contract|
|002 telemetry transform|SUCCESS,preserved|
|003 telemetry integration|SUCCESS;013rerun11/11|
|004 OIDC transform|SUCCESS,preserved|
|005 Keycloak integration|SUCCESS;013rerun14/14|
|006 credentials transform|SUCCESS,preserved|
|007 credentials integration|SUCCESS;013rerun11/11|
|008 S3 transform|SUCCESS,preserved|
|009 S3 integration/authorized repairs|SUCCESS;013rerun18/18|
|010 SQL transform|SUCCESS,preserved|
|011 SQL integration/formal refreeze|SUCCESS;013rerun10/10|
|012 Radius hosting transform|SUCCESS;definition unchanged,offline validation rerun|
|013 hosting integration/consolidation|SUCCESS,9/9;combined116/116|

Earlier failed/blocked history remains in plan/reports; not relabeled passes.
001–008 historical results are not retroactively called strict clean builds;
current exactSDK/current source strict full build and affected units independently pass.

## Remaining live limitations

**UNVERIFIED:** live Collector OTLP/gRPC, Keycloak/AD/mappers/token exchange,
SeaweedFS protocols, real SQL Server2025+/login/schema initialization/upgrades,
site-CA wire TLS, actual image UID/architecture/startup, Radius Recipe resolution,
rad deploy/cluster/pods/replicas/route HTTPS, Secret/mount delivery/rotation,
deployed Azure twin and disconnected pod restart. No live service protocol,
database, CA, cluster or credential test was run or claimed passed.
Approved mocked-only acceptance makes these explicit follow-ups, not invented
blockers. Site owns registry mirrors/pinned images/Recipes, TLS ingress/DNS/CA,
SQL2025+and storage, Keycloak/Collector, Secrets/token mounts, persistence,
capacity/network policy and rollout. No platform/shared resource was touched.

## Exact task013 changed files

Test-code changes only:
1. `test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/AzureLocalHostingPostMigrationIT.cs` — new9Facts.
2. `test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/AzureLocalTestData.cs` — nested overlay support.

Tracking/evidence:
3. `.github/modernize/azure-local-r4-remaining-ports/plan.md` —013timeline only.
4. `.github/modernize/azure-local-r4-remaining-ports/.metadata/tasks.json` —013status/taskSummary only.
5. `.github/modernize/azure-local-r4-remaining-ports/.metadata/summary.json` — schema-valid consolidated13task summary.
6. `.github/modernize/azure-local-r4-remaining-ports/013-integrationTest-azure-local-hosting/attempt-1-start.md`.
7. Same task folder: `post-migration-plan.md`.
8. Same task folder: `summary-before013.json` — exact original summary archive.
9. Same task folder: `verify-evidence.py`.
10. Same task folder: `verification-summary.md` — this consolidated report.
11. Same task folder: `attempt-1-timing.json`.
12. `.github/modernize/code-migration/20261211151132/plan.md` — pointer to approved existing plan, not regenerated plan.
13. Same session folder: `progress.md`.
14. Same session folder: `summary.md`.

Generated evidence (not source changes): `TestResults/013-attempt1-*.trx`
(3focused attempts,7individual categories,combined,6unit suites).
Uncommitted status also contains all preexisting migration edits; do not mistake
them for013changes. Read-only VCS tool listing returned them for user review;
tool omits tooling paths from its main list, so those are enumerated above.
No commit/push/stash/reset/discard/branch operation performed.

## Timing and cumulative accounting

Final checkpoint and calculated totals follow after final persistence/TRX/schema/
integrity readback. All diagnostic/test iterations above are within one continuous
attempt, not separately invented task retries. Gaps between historical attempts
are excluded; no active-work duration inferred from calendar time.

**Actual finish checkpoint2026-12-11T15:38:29.5362171+05:30**, after final
report/plan/status/TRX/schema/protected-integrity readback **37/37PASS**.
Elapsed/cumulative013 **00:26:44.5294034 (1604.5294034s)**.
Only final timing/status serialization and readback follow this checkpoint,
consistent with earlier task accounting. No additional build/test/repair interval
is hidden after the finish.

Calendar elapsed from2026-12-10T19:39:00+05:30:
**19:59:29.5362171 (71969.5362171s)**.
Sum of known recorded attempted wall-clock intervals, excluding gaps and uncertain
009attempt3: **22847.9353678s**, including0131604.5294034s.
Separate reported-duration sum including009attempt3's uncertain772.417s:
**23620.3523678s**. These sums exclude planning, administrative no-attempt entries
and unrecorded first-run draft work; they are not total active-work estimates.
The uncertain duration is not silently assigned a precise start/end.
Machine-readable ledger: [attempt-1-timing.json](attempt-1-timing.json).

Preserved009cumulative4029.1653955s (attempt3 reported772.417s uncertainty);
0101170.6890595s;011attempt1346.7834407s+attempt21105.0285330s=
1451.8119737s;012start2026-12-11T14:54:55.4244009+05:30,
end2026-12-11T15:09:49.5809366+05:30,894.1565357s.
Recorded001–008 coordinator task intervals total14470s (2626+1433+1868+
1773+1657+1260+1336+2517), not approximate prose-minute estimates.
001–012 reported attempt sum22015.8229644s; excluding uncertain009attempt3:
**21243.4059644s**. Calendar elapsed from2026-12-10T19:39+05:30
is a different quantity, calculated at the final checkpoint below.
