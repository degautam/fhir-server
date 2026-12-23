# Modernization Plan: Azure Local ports 2–7 for the R4 FHIR host

**Project**: Microsoft FHIR Server
**Language**: `dotnet`
**Branch**: `users/degautam/azure-local-port`. Don't create a new branch.
**Status**: Tasks001–013 SUCCESS under the approved offline/mocked acceptance.
**Execution**: Complete; live-service/cluster/disconnected checks remain UNVERIFIED.
No assessment was run. Historical execution entries below remain preserved.

## Technical Framework

- C# / ASP.NET Core, target framework `net11.0`, SDK pinned by `global.json` (`11.0.100`).
- MSBuild solution `Microsoft.Health.Fhir.sln`, centrally managed NuGet packages.
- Telemetry: Application Insights (`Microsoft.ApplicationInsights.AspNetCore`) and an
  OpenTelemetry provider that exports to Azure Monitor (`UseAzureMonitor`).
- Sign-in: JWT bearer with Entra ID authority/audience, SMART on FHIR, `AadSmartOnFhirProxy`.
- Credentials: `ManagedIdentityCredential` and `TokenCredential` in Core, Shared.Web and Shared.Api,
  and in the export and import initializers.
- Storage: Azure Blob (`Azure.Storage.Blobs`) for `$export`, `$import` and anonymization config.
- Database: Azure SQL / SQL Server, reached with Entra managed identity in the Azure templates
  (`Authentication=ActiveDirectoryMSI`). Cosmos DB is also available.
- Hosting: Container Apps Bicep and App Service ARM templates under `samples/templates`;
  Docker image `build/docker/Dockerfile` (`USER app`).
- Tests: xUnit v3, NSubstitute, Microsoft.Testing.Platform. Key Vault port already done
  (`Category=SecretsConfiguration`).

## Overview

This plan ports the R4 host's last six Azure dependencies to Azure Local, in **Azure and
Azure Local** mode. Each port:

- Keeps today's Azure implementation and committed defaults unchanged. With the default
  configuration, the host behaves on Azure exactly as it does today.
- Adds the Azure Local implementation, chosen at startup from configuration (a provider
  setting or the presence of connection values), with no automatic fallback to Azure.
- Uses its own project porting skill from `.github/skills/`.
- Is followed by its own integration-test task that uses mocked dependencies, verified
  against a baseline frozen before any change.

This is code migration only. The plan provisions no Azure or Azure Local resources, builds or
pushes no image, and doesn't deploy.

## Migration Impact Summary

| # | Original service | Azure Local alternative | Selection | Skill |
|---|---|---|---|---|
| 1 | App Insights / Azure Monitor | OTel over OTLP to Collector | `Telemetry__Exporter` | `application-insights-to-opentelemetry-otlp` |
| 2 | Entra ID sign-in | Keycloak OIDC, same claims | Issuer/audience settings | `entra-id-to-keycloak-oidc` |
| 3 | Managed identity | Keycloak SA token / K8s Secret | Credential settings | `azure-managed-identity-to-keycloak` |
| 4 | Azure Blob Storage | SeaweedFS via S3 API | Provider / connection | `azure-blob-storage-to-seaweedfs-s3` |
| 5 | Azure SQL + Entra/MI | SQL Server container, SQL login | Connection settings | `azure-sql-to-sql-server-container` |
| 6 | App Service / ACA | AKS (Arc) with Radius `app.bicep` | Separate local definition | `azure-container-apps-to-aks-radius` |

All skills use location `project`.

**Turned off on Azure Local** (no port; settings applied by the hosting port, Azure code kept):
Cosmos DB (`DataStore=SqlServer`), ACR (`FhirServer:Operations:ConvertData:Enabled=false`,
empty registry lists, no ACR-backed OCI artifacts), Azure OpenAI
(`FhirServer:CoreFeatures:VectorSearch:Enabled=false`), Log Analytics (no workspace or ingestion),
Network Security Perimeter (no perimeter resources).

## Task Sequence

The task details are in `.metadata/tasks.json`. There are 13 tasks:

| ID | Type | Depends on |
|---|---|---|
| `001-setupBaseline` | setupBaseline | none |
| `002-transform-application-insights-to-opentelemetry-otlp` | transform | none |
| `003-integrationTest-telemetry-otlp` | integrationTest | 001, 002 |
| `004-transform-entra-id-to-keycloak-oidc` | transform | 003 |
| `005-integrationTest-keycloak-oidc` | integrationTest | 001, 004 |
| `006-transform-managed-identity-to-keycloak-or-kubernetes-secrets` | transform | 005 |
| `007-integrationTest-service-credentials` | integrationTest | 001, 006 |
| `008-transform-azure-blob-storage-to-seaweedfs-s3` | transform | 007 |
| `009-integrationTest-s3-object-storage` | integrationTest | 001, 008 |
| `010-transform-azure-sql-to-sql-server-container` | transform | 009 |
| `011-integrationTest-sql-server-container` | integrationTest | 001, 010 |
| `012-transform-container-apps-app-service-to-aks-radius` | transform | 011 |
| `013-integrationTest-azure-local-hosting` | integrationTest | 001, 012 |

The tasks run one after another: each port starts only after the previous port's integration
tests pass, so no two tasks edit the code at the same time. `001-setupBaseline` takes a
snapshot of `src` **before any live edit** and works only from that snapshot. It freezes one
test-case section per port (`TC-OTEL`, `TC-KC`, `TC-MI`, `TC-S3`, `TC-SQL`, `TC-HOST`) and one
infra-decision table in which every external dependency is mocked.

## Constraints and Context

### Loaded instructions

- `AGENTS.md`, `CLAUDE.md`, `.github/copilot-instructions.md`,
  `.github/instructions/fhir-security.instructions.md`.
- All six rulebook files: `charter.md`, `config-contract.md`, `platform.md`, `scope.md`,
  `targets.md`, `validation.md`.
- The per-port checklists in `.github/modernize/azure-local-runbook.md` (ports 2–7).
- Format reference: `.github/modernize/key-vault-to-on-site-kubernetes-secrets/`.
- No `.github/modernize/.memory/bias-patches.yaml` was found, so no patch constraints apply.

### Git handling (user requirement)

- **Don't commit or push, and don't stash, discard or reset anything,** without the user's
  explicit confirmation. This replaces the runbook's "choose commit" advice for this run.
- Leave every change uncommitted on `users/degautam/azure-local-port`. Don't create a
  `modernize/dotnet-<timestamp>` branch or any other branch.
- The untracked folder `samples/azure-local/aks/` and the committed k3d harness under
  `samples/azure-local/k3d/` must stay as they are.

### Binding scope

- Configure and test Azure Local only for `src/Microsoft.Health.Fhir.R4.Web`. Shared code
  must still build for R4B, R5 and STU3, which aren't configured or tested for Azure Local.
- Keep the application's public FHIR/SMART behavior. Authentication and authorization stay on.
- Use one application image for both targets. Azure defaults come from committed settings;
  Azure Local values come from environment variables, using the names in
  `config-contract.md` (`Telemetry__Exporter`, `OTEL_EXPORTER_OTLP_ENDPOINT`,
  `IDENTITY_TOKEN_FILE`, `IDENTITY_CLIENT_ID`, `IDENTITY_TOKEN_ENDPOINT`, `SSL_CERT_FILE`,
  `CONNECTION_<NAME>_<PROPERTY>`, secrets via `containerEnvFromSecrets`).
- If a required Azure Local value is missing, fail at startup with a message that names the
  setting, never its value.
- On an Azure Local path, don't add an Azure SDK client, Azure host name, Entra ID, managed
  identity or `DefaultAzureCredential`, and don't fall back to Azure. Don't hard-code or log
  endpoints or credentials. Don't disable certificate validation; trust the site CA through
  `SSL_CERT_FILE`.
- Don't add an SDK/framework upgrade, unrelated refactoring, assessment, infrastructure
  provisioning, deployment, image build/push or security/CVE task. The CVE task the skill
  would normally add is left out because the runbook and the user say "code migration only".
- Platform services in `platform.md` (alerting, networks, ingress, certificates, registry)
  are platform-team work, not code tasks.

## Deviations from the rulebook (user's explicit request)

1. **Several ports in one plan.** `charter.md` says to port one dependency per plan, and the
   runbook says to merge each port before starting the next. The user asked for all six in one
   plan. To limit the risk, this plan runs one port at a time, each with its own integration
   tests, and doesn't commit.
2. **Order.** `scope.md` orders the ports as telemetry, sign-in, **SQL, managed identity,
   Blob**, hosting. The user asked for telemetry, sign-in, **managed identity, Blob, SQL**,
   hosting. So task 006 creates the credential-selection seam and the Keycloak token path, and
   records the S3-key and SQL-login replacements in its inventory. Tasks 008 and 010 implement
   those replacements. No task may contradict an earlier one.
3. **Mocked tests only.** `validation.md` item 4 asks for tests against real Keycloak, SeaweedFS
   and SQL Server containers. By request, those checks are mocked and are reported as
   **unverified**, never as passed.

## Verification Approach

- Build successfully before writing executable tests (`AGENTS.md`).
- In each integration-test task, build the host through the production `Program`/`Startup` with
  TestServer. Keep configuration, dependency injection, binding, validation and the
  authentication/authorization handlers real. Mock only the external boundaries (collector,
  issuer, IMDS/token endpoint, S3/Blob transport, SQL, Cosmos, ACR, OpenAI).
- Use outbound tripwires to prove that no Azure host name and no IMDS endpoint is contacted on
  Azure Local paths. Use synthetic test data only.
- Each port adds a test category (`TelemetryOtlp`, `KeycloakAuthentication`,
  `ServiceCredentials`, `S3ObjectStorage`, `SqlServerContainer`, `AzureLocalHosting`). Each run
  must select a nonzero number of tests.
- Commands, run from the repository root:

```powershell
dotnet build Microsoft.Health.Fhir.sln --configuration Release -warnaserror
dotnet test --project src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj --configuration Release --no-build -- --report-trx
dotnet test --project test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj --configuration Release --no-build -- --filter-trait "Category=<PortCategory>" --report-trx
```

- Also run the existing tests for the other affected projects (Api, Core, Azure, SqlServer
  unit tests). Task 013 reruns every category this plan adds, plus `SecretsConfiguration`.
- A known, unrelated build failure: the `VerifyExactSdkVersion` guard fails in 4 E2E projects
  when the installed SDK isn't 11.0.100. Record it separately and don't fix it here.
- These remain **unverified**: wire compatibility with a live Collector, Keycloak, SeaweedFS
  and SQL Server 2025; actual Kubernetes delivery; `rad deploy`; restart with the link to Azure
  cut.

## Execution Timeline

### Task013 attempt1 — SUCCESS (final approved offline/mocked acceptance)

Actual first capture **2026-12-11T15:11:45.0068137+05:30** persisted FIRST
in013/attempt-1-start.md. Existing plan followed,no regeneration;001–012task
objects unchanged. Nine frozen TC-HOST cases produce exactly9Facts in the
production R4 Program/Startup/TestServer with real config/DI/auth/authz/health/
forwarding and mocked external boundaries. Nested existing overlay references
supported; no baseline/production/default/package/SDK/security edits.

Health local+Azure twins200/503; gated/trusted forwarded scheme/host/FHIR link
baseURL;disabled Cosmos/embedding/ACR calls;two cold local lifetimes each
metadata200/read200/anonymous401/noRoles403;site-only mock issuer/Collector;
zero final realHTTP/SQLopens/AzureIdentity/forbiddenAzure/IMDS requests.
Frozen TaskHosting=false/SQL-worker substitutions disclosed,not live background
DB operation. First-run escaped OTLP shutdown transport and null SQL-connectivity
mock-health failures repaired at external seams,not by relaxing expectations.
All earlier failed TRXs/analyzer failures retained.

Exact mandated SDK11.0.100/PATH-prefixed strict complete Release build before
test authoring107.90s and final5.85s both0warnings/errors. Required affected
units5838pass/10unchanged skips;additional R4Core2408pass/1existing skip.
Every required category:OTLP11/Keycloak14/Credentials11/S3 18/SQL10/Hosting9/
Secrets43,allPASS;combined116/116PASS. Unique including extra R4Core:
8373selected/**8362passed/0failed/11existing skips**,no repeated-run double count.
Cached Bicep0.42.1/Radius0.60 compile0diagnostics;static56/56PASS.
Final14TRX/schema/integrity/method identity readback37/37PASS.

Whole13entry `.metadata/summary.json` validates unchanged installed schema,
0findings. Original41-finding summary retained intact in013/summary-before013.json;
historical goal/counts preserved,missing already-successful transform entries
consolidated,overlong historical prose condensed with archive references.
No goalStatus in tasks.json;all001–012task objects and prior success evidence
remain intact. Frozen35/protected templates/k3d/untrackedAKS/SDK/packages and
prior dependency/timezone/collection/provider isolation fixes preserved.

CVE fetch failed UNVERIFIED;consistency tool empty diff/manual scoped review;
actual completeness searches. Live protocols/SQL2025/schema/siteCA TLS,
Recipe/Secret delivery/rad deploy/cluster/externalHTTPS/disconnected restart
remain **UNVERIFIED** under approved offline acceptance. No image/resource/
deployment/VCS mutation or commit. Final timing/calculated totals appended
after persistence readback: actual finish **2026-12-11T15:38:29.5362171+05:30**;
elapsed/cumulative013 **00:26:44.5294034 (1604.5294034s)**. One continuous
attempt;only final timing/status serialization/readback follows.
Calendar elapsed since2026-12-10T19:39+05:30 **19:59:29.5362171
(71969.5362171s)**,not active work. Known recorded attempted intervals excluding
gaps/uncertain009attempt3 **22847.9353678s**;separate reported sum including
uncertain772.417s **23620.3523678s**. Excludes planning/administrative no-attempt
entries/unrecorded drafts. Prior0094029.1653955s/attempt3 uncertainty,
0101170.6890595s,011346.7834407s+1105.0285330s=1451.8119737s,
012894.1565357s retained. Full exact commands/counts/changed files:
[task013 consolidated report](013-integrationTest-azure-local-hosting/verification-summary.md).

### Task012 attempt1 — SUCCESS (approved offline acceptance)

Actual first capture **2026-12-11T14:54:55.4244009+05:30**, persisted FIRST in
012/attempt-1-start.md. Only012 executed; prerequisite011 accepted,001–011
task objects preserved and013 unstarted. No plan regeneration or VCS/commit/
deployment/image/cluster/resource mutation. All protected samples/templates and
the35-file frozen baseline are byte-identical to entry, including011's exact
MSI8/valid128-character password corrections.

Separate `deploy/azure-local/r4/app.bicep`: Radius portable container/route and
existing SQL/storage connections; catalog Kubernetes Recipes selected by
site-owned environment bindings. Two replicas, CPU/memory requests/limits,
UID1654/non-root/seccomp/no privilege escalation, HTTP8080 and unchanged
`/health/check` probe contract. Site registry/image parameters require SHA256
pinning. Secrets only via Pack containerEnvFromSecrets; storage auto-injection
disabled. Exact Recipe/connection variables read directly; only envFrom auth
aliases use Kubernetes expansion. Catalog has no telemetry/identity portable
types, so Pack otlpEndpoint/oauthIssuer supply those dependencies, not fake types.
All disabled-feature settings applied; auth/authorization remain enabled.
Existing configuration-gated forwarded headers/trust lists and production
health route reused without production source/default changes.

Exact-SDK11.0.100/PATH-prefixed complete strict Release build PASS9.50s BEFORE
new focused tests. Routine new-harness compile failures (missing TestHost
reference26.54s; obsolete WebHostBuilder42.29s) fixed using centrally pinned
test-only TestHost and supported HostBuilder, no suppression or gate change.
Subsequent strict builds PASS7.96s and final6.53s,0warnings/errors.
New focused12/12; affected Web150/API1922/Core1842/SQL1685 pass;
Azure239pass/10unchanged skips. Unique5848selected/**5838passed/0failed/
10skipped**. All6TRXs read back; focused rerun not double-counted.
No TC-HOST integration case or task013 category executed.

Cached-only Bicep0.42.1/Radius0.60 compiles with0diagnostics;
**56/56 offline static checks PASS**, including exact catalog bytes/order,
all runtime configuration producers, protected trees, all non012 metadata
objects and prior011 SDK/package checksums. Scoped012 composed summary schema
PASS;41unrelated historical summary findings and13preexisting whole-task-schema
composition findings reported, not silently repaired. goalStatus only in summary.

Site-owned ingress/certs/registry/networks/Secrets, SQL2025+ (not catalog2022
default), verified TLS, Keycloak, SeaweedFS and Collector prerequisites explicit.
Live image/Recipe/Secret delivery/cluster/service protocols/HTTPS/disconnected
restart **UNVERIFIED**. Probe Degraded=200 startup grace is retained, not new
strict readiness. Full commands, changed files, limitations and timing:
[task012 report](012-transform-container-apps-app-service-to-aks-radius/verification-summary.md).
Actual finish after report/TRX/schema/integrity readback:
**2026-12-11T15:09:49.5809366+05:30**. Attempt1 elapsed wall-clock
**00:14:54.1565357 (894.1565357s)**; cumulative012 **894.1565357s**.
One continuous attempt includes routine repairs, no inter-attempt gap or invented
active duration. Only final timing/status serialization/readback follows.
Prior0094029.1653955s/attempt3 uncertainty,0101170.6890595s,
011attempt1346.7834407s/attempt21105.0285330s/cumulative1451.8119737s
unchanged. Stop after012;013 remains pending/unstarted.

### Task011 attempt2 — formal scoped re-freeze; SUCCESS (offline acceptance)

Actual first capture **2026-12-11T14:34:37.7677775+05:30**, persisted first in
task011/attempt-2-start.md. Only011 executed;001–010 task objects and012–013
untouched. No plan regeneration or VCS/commit/deployment/image/resource mutation.
User authorizes formal baseline correction; original Azure MSI input preserved.
Unfreeze/amend/re-validate/re-freeze corrects erroneous enum7 expectation to
exact8 (official enum definition; same sign-in semantics != numeric equality).
An independently exposed TC005 fixture defect generated148-character password
above driver limit128; second scoped formal cycle retains all required special
inputs/injection keywords and strict expected properties at maximum-valid128.
History/original/amended files and full manifests retained under011/refreeze-20261211.
Original269BA aggregate reproduced; other33 frozen files byte-identical.

Exactly10 SQL Facts use production R4 Program/Startup and DefaultSqlConnectionBuilder,
with external/store/schema-execution boundaries mocked and no SQL opened.
Default-false harness seam preserves earlier tests. Exact-SDK/PATH-prefixed
strict complete Release solution build passed before test authoring17.54s and
finally8.50s,0 warnings/errors. SQL**10/10**, combined mocked**107/107**;
full SQL1685/Web138/API1922/Core1842 pass;Azure239pass/10unchanged skips.
Final unique**5943selected/5933passed/0failed/10skipped**. Initial analyzer/setup/
invalid-fixture failures retained and repaired without weakening gates.
CVE fetch failed UNVERIFIED; consistency tool empty diff/manual scoped review;
completeness guidelines followed by actual searches. Live SQL2025/schema/site-CA
wire TLS **UNVERIFIED** under approved offline deviation, no credential prerequisite.
All dependencies/SDK/audits/warnings/previous UTC/collection/provider fixes preserved.

Actual finish after final report/TRX/schema/integrity readback:
**2026-12-11T14:53:02.7963105+05:30**. Attempt2 elapsed wall-clock
**00:18:25.0285330 (1105.0285330s)**; cumulative011 **1451.8119737s** =
prior attempt1 **346.7834407s** + attempt2. Attempts remain separately recorded;
only continuous attempt durations summed, gaps excluded, no invented active
duration. Only final timing serialization/readback follows this checkpoint.
Scoped011 composed summary schema PASS;43 historical unrelated whole-summary
schema findings preserved, not repaired by modifying previous task entries.
Task009 cumulative4029.1653955s/attempt3 uncertainty and task010 exact timing
(13:57:36.1451870–14:17:06.8342465+05:30,1170.6890595s) remain unchanged.
Full commands/counts/baseline history/changed files:
[task011 report](011-integrationTest-sql-server-container/verification-summary.md).

### Task011 attempt1 — BLOCKED / NEEDS_INPUT at frozen spec readiness

Actual first capture **2026-12-11T14:18:53.4648180+05:30**, persisted before
execution. Prerequisites001 and010 are success; historical blocked dependency
entries below remain history. Only011 attempted;001–010 objects/statuses and
012–013 untouched. No executable tests/code/manifests authored or changed.

Frozen TC-SQL001 requires unchanged Authentication=ActiveDirectoryMSI but its
expected enum is ActiveDirectoryManagedIdentity, asserting those values equal.
Fresh installed SqlClient enum diagnostic returns **MSI=8,ManagedIdentity=7,
Equal=False,exit2**. Prior PowerShell facade/dependency/init probe errors retained
in report, not passes. Spec readiness failed; verify-test-baseline steps3/8
require explicit coordinator re-freeze handoff before executable generation.
Did not normalize expectation or change Azure authentication to fake a pass.
Needed input: authorize/provide consistent formally re-frozen TC-SQL acceptance.
Frozen35 unchanged; no credentials or real SQL needed to resolve this blocker.

**0/10 TC-SQL executed**, nonzero category criterion unsatisfied. Builds, affected
unit tests and mandatory validation gates not reached at readiness handoff,
NOT waived or passed; task011 remains pending, never success.
Live SQL2025/schema/site-CA TLS **UNVERIFIED**, not an approved mocked-gate
prerequisite. No restores/installations, VCS/deployment/resource mutations or
012–013 execution. Task009 cumulative4029.1653955s/attempt3 uncertainty and
task010 exact1170.6890595s timing preserved.
Actual finish after final integrity/schema readback:
**2026-12-11T14:24:40.2482587+05:30**. Elapsed wall-clock **00:05:46.7834407
(346.7834407s)**; cumulative011 **346.7834407s**. Only final timing
serialization follows this checkpoint. One continuous wall-clock attempt
includes all diagnostic/reporting iterations, not active-work time;
historical blocked-without-attempt evaluations contribute zero duration.
Exact command/results and all modified paths:
[task011 report](011-integrationTest-sql-server-container/verification-summary.md).

### Task010 attempt1 — native SQL Server connection; SUCCESS (offline criteria)

Actual first clock capture **2026-12-11T13:57:36.1451870+05:30**, persisted
before execution. Only010 authorized/executed;009 success accepted, no invented
live009 prerequisite. Historical010 blocked-without-attempt evaluations carry
no task duration. One continuous attempt; validation iterations retained.

Added SQL-project native configuration reader and minimal shared Startup wiring.
Requires DataStore=SqlServer, Radius sql parts, application login from Secret,
TLS=required/Encrypt=True/TrustServerCertificate=False,SSL_CERT_FILE; no Azure
token/credential/fallback. Partial/conflicting/missing settings fail secret-safely
before service composition. Azure defaults/string-only paths and schema behavior
unchanged. SQL2025+ remains required for vector types. No dependencies changed.

Explicit LOCALAPPDATA dotnet11.0.100/PATH-prefixed strict full solution build
passed before new tests139.53s and final10.00s,0 warnings/errors. Final SQL1685,
Web138,API1922,Core1842 all pass;Azure239pass/10existing skips;existing mocked
categories97/97. New31/31 pass;5933selected/5923pass/0fail/10existing skips.
Initial new-test formatting/trait/enum-assumption failures and zero-selection
filter attempt were corrected without weakening gates; evidence retained.

Opaque build tool86/86PASS lacks executable proof; hardcoded Debug/bare-dotnet
test tool failed,not counted passed. Required explicit Release commands
independently pass. CVE tool fetch failed,UNVERIFIED;no dependency edits.
Consistency tool diff empty;manual scoped review and actual completeness
searches found no issue. Live SQL2025/login/site-CA TLS/schema **UNVERIFIED**:
Docker pipe missing/no1433 listener,per approved offline plan.
Task009 cumulative **4029.1653955s**,attempt3 uncertainty and latest attempt6
**530.7256976s**,**2026-12-11T13:14:55.2446594+05:30** to
**2026-12-11T13:23:45.9703570+05:30**,unchanged. Frozen35/global.json/package/
non010 task fingerprints match. No branch/VCS mutation,deployment,image,
shared-resource or011–013 execution.

Actual finish after final integrity/schema/TRX/persistence readback:
**2026-12-11T14:17:06.8342465+05:30**. Elapsed wall-clock **00:19:30.6890595
(1170.6890595s)**; cumulative010 **1170.6890595s**, one attempt, excluding
gaps. Only final timing serialization/readback follows this checkpoint.
Full commands,paths/results and limitations:
[task010 report](010-transform-azure-sql-to-sql-server-container/verification-summary.md).

### Task 009 repair attempt 6 — authorized Smart isolation repair; SUCCESS

Actual first clock capture **2026-12-11T13:14:55.2446594+05:30**.
User selected **Authorize additional repair**; no repeated approval request.
Only task009 resumed. Contract: Smart's compartment-aware process-wide provider
must remain stable from setup through validation. Historical TRX shows DataStore
tests overlapping the failed Patient case. A deterministic diagnostic interleaved
the real DataStore constructor after Smart setup: provider identity changed,
Patient became false globally but remained true on Smart's captured provider,
and the original Patient test threw the same compartmentType ArgumentException.
Exact historical assignment wasn't logged, so not claimed instruction-level proof.
Added focused assembly metadata regression; it failed for missing collection.
Annotated Smart with existing ModelInfoProviderSerialCollection (nonparallel);
no production authorization change, assertion relaxation, skip or suite serialization.
Temporary diagnostic removed after evidence; prior UTC/snapshot repairs preserved.

Pre-regression strict Release solution build passed13:16:07.2766369+05:30;
final strict full solution build passed13:18:50.9655728+05:30, both0 warnings/errors.
Every build/test used mandated LOCALAPPDATA executable and process PATH prefix,
SDK11.0.100; no global.json, package/audit/SDK changes.
Full unfiltered Core **1842/1842,exit0**, finished13:19:42.2325211+05:30;
focused124/124 (includes Smart13 and prior repairs104), S3 integration18/18,
combined mocked categories97/97, Azure239 pass/10existing skips, Web134/134,
API1922/1922, SQL1658/1658, focused S3 units94/6/5; all final commands exited0.
Temporary diagnostic build/header/init failures and expected red regression
remain in report; none counted passed. No unrelated final suite failure waived.
All18 frozen TC-S3 cases pass using mock external boundaries; live SeaweedFS
**UNVERIFIED** (Docker pipe unavailable), explicitly permitted by009 acceptance.
Frozen35 files, prior repairs and NewtonsoftJson11.0.1/Bcl.Cryptography10.0.16
patches preserved. Only009 completion/status/tracking updated;001–008 and010–013
objects unchanged. No VCS mutation or downstream work. Historical blocked
downstream reports are retained as history, not permission to execute.
Exact commands/TRXs/source files:
[verification-summary](009-integrationTest-s3-object-storage/verification-summary.md).
Actual finish after successful integrity/schema/TRX/persistence readback:
**2026-12-11T13:23:45.9703570+05:30**; elapsed **00:08:50.7256976
(530.7256976s)**. Prior cumulative3498.4396979s + attempt6 =
**4029.1653955s**, excluding gaps; attempt3 reported772.417s uncertainty retained.
Only final timing serialization/readback follows this finish checkpoint.
All35 frozen files/global.json/package and non009 task/summary fingerprints
matched initial capture. Task009 goalStatus18total/18passed/0failed stays only in
summary.json; its entry validated against installed summary schema.

### Task 009 repair attempt 5 — authorized residual Core repairs

Actual first clock capture **2026-12-11T12:53:51.5156925+05:30**.
User explicitly approved residual Core timezone and concurrent collection repairs.
Only task009 is resumed; no new plan or downstream gate/status edits.
Contract: bulk-update surrogate bounds are UTC (including unspecified-kind UTC
queue timestamps); concurrent set materialization must take one snapshot, not
separate Count/CopyTo observations. Repair those production boundaries, build
before adding regression tests, then run strict Release complete solution build,
full Core and affected Azure/Web/API/SQL suites, S3 category and combined mocked
categories. Preserve all frozen files and prior dependency patches. Live
SeaweedFS remains UNVERIFIED under the approved mocked-only acceptance.
Attempt4's failure remains historical evidence, not waived or erased.
Initial tool build passed86/86 in151.55s; executable/strict-warning provenance
is not exposed by that tool, so it is not the mandated-command acceptance build.
Final complete strict Release solution build passed **zero warnings/errors** at
**2026-12-11T13:05:26.2549983+05:30**. Build passed before regression authoring at
13:01:05.7046203+05:30. Production UTC range bounds and atomic set ToList snapshot
repaired; four regression cases added without changing existing assertions.
Authorized classes **104/104**, S3 **18/18**, combined mocked categories **97/97**;
Azure239 passed/10 existing skips, Web134/134, API1922/1922, SQL1658/1658, focused
S3 units94/6/5; all these test commands exited0 using mandated executable/PATH.
Required full Core **FAIL:1840 passed/1 failed,exit2**, not waived: new
SmartCompartmentSearchRewriterTests formal Patient membership case rejects a valid
type through shared static ModelInfoProvider. Initial45 timezone failures and
ThreadSafeHashSet mixed-operation failure now pass. Smart class13/13 in isolation
is diagnostic only, never a full-suite pass. Static provider is overwritten by
parallel tests; repository already has ModelInfoProviderSerialCollection.

**Task009 pending / NEEDS_INPUT** beyond completed residual-repair authorization:
authorize the additional SmartCompartmentSearchRewriterTests test-isolation
collection annotation plus rebuild/full-Core validation, **or** leave009 pending
for the test owner. No repeated approval request for the completed UTC/snapshot
repairs, no retry-to-green, no downstream execution/gate/object edits.
Intermediate analyzer failure, new regression token-matcher failure, and
overlapping-test output-lock build failure retained in report, not called passed.
Helper CVE fetch failed; empty consistency diff is not automated proof. Actual
completeness searches respected retained Azure. Accepted builds/tests use exact
SDK11.0.100 executable; no package/global.json/guard/frozen edits.
Live SeaweedFS explicitly **UNVERIFIED** under009 mocked-only requirements.
Full commands/counts/source files: [verification-summary](009-integrationTest-s3-object-storage/verification-summary.md).
Attempt5 actual end after successful persistence/integrity readback:
**2026-12-11T13:09:44.2541099+05:30**; elapsed **00:15:52.7384174
(952.7384174s)**. Only final timing serialization follows that checkpoint.
Prior cumulative2545.7012805s + attempt5 = **3498.4396979s**, excluding gaps,
including failed attempts/reporting and using attempt3's reported772.417s
precision (no fabricated final timestamp). Readback confirmed all35 frozen
files/global.json/package manifest unchanged, non009 task/summary fingerprints
unchanged,009 pending, goalStatus18/18/0 in summary.json only. Initial summary
length readback caught a205-character follow-up; shortened to194 and revalidated.

### Task 009 repair attempt 4 — current disposition

The current request authorizes task009 repair and supersedes historical
no-remediation/no-retry text below **only for 009**. No task010–013 execution
or gate changes. Tasks001–008 success retained; branch/HEAD retained.

| Attempt | Actual start | Finish after report preparation | Elapsed |
|---|---|---|---|
| 009 attempt4 (S3 contract PASS; overall pending / NEEDS_INPUT) | 2026-12-11T12:21:25.9414564+05:30 | 2026-12-11T12:45:30.2921602+05:30 | 00:24:04.3507038 (1444.3507038s) |

Final timestamp serialization follows this finish after tracking readback. The
report-preparation checkpoint was12:43:58.1302696+05:30 (1352.1888132s). Coordinator
start **2026-12-11T12:20:34.1488868+05:30**; coordinator-to-finish
**1496.1432734s**. Historical attempt1 **124.7357318s** + attempt2
**204.1978449s** + reported attempt3 **772.417s** = **1101.3505767s**;
including this attempt = **2545.7012805s** (reported-duration precision for
attempt3; excludes gaps; no invented attempt3 final timestamp).

Inspected the required executable's junction to `C:\Program Files\dotnet`
before installation. Exact SDK11.0.100 was missing. Official signed EXE was a
logged no-op, not an installation pass; official full-SDK install script added
11.0.100 side-by-side with SkipNonVersionedFiles, retaining 11.0.101 and the
other SDKs. Mandated executable now selects11.0.100. No SDK guard bypass,
global.json override, host shim or deletion. Prior NewtonsoftJson11.0.1 and
Bcl.Cryptography10.0.16 patches preserved.

Strict Release **complete solution** builds exit0, **zero warnings/errors**:
first before test writing at 12:26:26.6692634+05:30; final
12:37:42.7687091+05:30. Every build/test used the mandated executable and
process PATH prefix. Correct initial discovery proved absent S3 integration
tests; added exactly18 frozen-case Facts. Final **S3 18/18**, combined existing
mocked categories plus S3 **97/97**, exits0. Azure unit239 passed/10 existing
conditional skips, Web134/134, API1922/1922; S3-focused94/6/5 pass. Mock transport
repairs cover Azure synchronous/BOM/Latest-block behavior, real provider
registration assertions, and S3 paged cleanup. No production changes.

Task-coupled UTC queue mock setup repaired in four existing import/export test
files: SQL139 failures → **1658/1658 pass**, Core import4 failures → **12/12
focused pass**. No assertion relaxation/skips. Full Core latest is **FAIL**,
**1791 passed/46 failed, exit2**:45 baseline BulkUpdateOrchestratorJob
UTC-MinValue underflows plus one observed ThreadSafeHashSet concurrent
ToList/CopyTo race. Focused concurrency class18/18 afterward does not erase the
full-suite failure. Both residual production files and the concurrency test
match HEAD. Coordinator **NEEDS_INPUT**: route unchanged Core defects to
implementation owner or explicitly waive exact residual failures; do not start
010–013. No broad suite retry requested.

Live SeaweedFS/TLS/Kubernetes/SQL2025 runtime **UNVERIFIED**. Docker daemon
unavailable; approved mocked-only scope retained. Frozen35-file aggregate
`016A51FCE1C97BD4921C22CE9804E7198761DCB63CF7E6BD0294DEA50EB7555C`
unchanged. Exact commands, earlier failed drafts and runtime counts:
[verification-summary](009-integrationTest-s3-object-storage/verification-summary.md).
Task009 is **pending**, not success; goalStatus18 passed/0 failed describes the
actual frozen integration run, not the failing full Core suite. No current
access-policy denial observed. Readback at **2026-12-11T12:45:30.2921602+05:30**
confirmed task009 pending and18/18/0 goalStatus in summary.json, no goalStatus
in tasks.json, matching final timestamps, frozen/global.json hashes unchanged.
All non009 task/summary object fingerprints match before/after, including001–008
success and010–013 gates. Tracking writes persisted. Finish includes this
administrative readback; only final timestamp serialization follows.

Task 009 repair/retry attempt 3 is authorized by the current request, superseding
the historical no-remediation disposition **only for 009**. Coordinator request
loading began **2026-12-11T12:03:36.1812403+05:30**; worker first clock capture
**2026-12-11T12:04:28.1737844+05:30**. Follow this existing plan, frozen TC-S3
and cve-remediation (maximum three build-fix attempts). Verify advisory/feed
patch releases and manifest ownership; minimally patch only the vulnerable
dependencies, then run strict solution and smallest relevant builds without
audit suppression or SDK-guard bypass. Build errors must be resolved before
new test authoring. No new plan, VCS mutations, or work on 010–013.
Current/cumulative timing and validation outcome will be appended below.

Overall process start: **2026-12-10 19:39 +05:30**. Each task records its start and finish
times in its `taskSummary` and in this table.

| Step | Start | Finish | Elapsed |
|---|---|---|---|
| Planning (this plan) | 2026-12-10 19:39 +05:30 | 2026-12-10 19:46 +05:30 | ~7 min |
| 001-setupBaseline | 2026-12-10 19:53 +05:30 | 2026-12-10 20:36 +05:30 | ~44 min |
| 002-transform-application-insights-to-opentelemetry-otlp | 2026-12-10 20:38 +05:30 | 2026-12-10 21:02 +05:30 | ~24 min |
| 003-integrationTest-telemetry-otlp | 2026-12-10 21:04 +05:30 | 2026-12-10 21:35 +05:30 | ~31 min |
| 004-transform-entra-id-to-keycloak-oidc | 2026-12-10 21:36 +05:30 | 2026-12-10 22:06 +05:30 | ~30 min |
| 005-integrationTest-keycloak-oidc | 2026-12-11 08:14 +05:30 | 2026-12-11 08:41 +05:30 | ~28 min |
| 006-transform-managed-identity-to-keycloak-or-kubernetes-secrets | 2026-12-11 08:43 +05:30 | 2026-12-11 09:04 +05:30 | ~21 min |
| 007-integrationTest-service-credentials | 2026-12-11 09:05 +05:30 | 2026-12-11 09:27 +05:30 | ~22 min |
| 008-transform-azure-blob-storage-to-seaweedfs-s3 | 2026-12-11 09:29 +05:30 | 2026-12-11 10:11 +05:30 | ~42 min |
| 009-integrationTest-s3-object-storage (attempt 1; BLOCKED: mandated SDK absent) | 2026-12-11T11:02:21.8803265+05:30 | 2026-12-11T11:04:26.6160583+05:30 | 00:02:04.7357318 |
| 009-integrationTest-s3-object-storage (attempt 2; retry BLOCKED: strict build NU1903) | 2026-12-11T11:37:25.4338465+05:30 | 2026-12-11T11:40:49.6316914+05:30 | 00:03:24.1978449 (204.1978449 s) |
| 009 cumulative attempts 1+2 (includes failed/blocked/reporting time; excludes gap) | | | 00:05:28.9335767 (328.9335767 s) |
| 010-transform-azure-sql-to-sql-server-container — BLOCKED-WITHOUT-ATTEMPT (009 not PASS) | | | |
| 011-integrationTest-sql-server-container — BLOCKED-WITHOUT-ATTEMPT (010 not PASS; 001 success) | | | |
| 012-transform-container-apps-app-service-to-aks-radius — BLOCKED-WITHOUT-ATTEMPT (011 not PASS) | | | |
| 013-integrationTest-azure-local-hosting — BLOCKED-WITHOUT-ATTEMPT (012 not PASS; 001 success) | | | |
| **Total (19:39 → last finish)** | | | |

Note: the first run aborted after 004 (004 finished 2026-12-10 22:06 +05:30; the run failed at about 22:41 +05:30 with a model-service error, '400 The requested model is not supported', before 005 recorded anything). Execution resumed on 2026-12-11 at about 08:12 +05:30.

Task 009 attempt 1 stopped at its prerequisite gate: the required
`%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe` does not exist. No build/test or
executable-test authoring occurred; all 18 TC-S3 cases remain unexecuted. The finish
above includes report preparation and final metadata/integrity verification
(blocker decision was at 2026-12-11T11:03:23.1605810+05:30).
No retry/resume was performed during attempt 1. Freshly approved attempt 2 started
2026-12-11T11:37:25.4338465+05:30; mandated executable verified (--info exit 0,
SDK 11.0.101). See
`009-integrationTest-s3-object-storage/runtime-validation-report.md`.
Tasks 010–013 were not started; this entry changes the timeline only, not the approved plan.

Retry attempt 2: required executable repaired (`--info` exit 0, SDK 11.0.101).
Controlled Release solution build with `-warnaserror` exited **1** at restore,
53 NU1903 errors (Microsoft.AspNetCore.Mvc.NewtonsoftJson 11.0.0,
Microsoft.Bcl.Cryptography 10.0.2). No warning exceptions or SDK-guard bypass.
AGENTS build gate prevented test authoring; no tests launched, all 18 TC-S3
still unexecuted. Coordinator **NEEDS_INPUT** on compliant build remediation
or an explicitly revised NU1903 policy. Finish captured after report preparation;
final timestamp serialization/metadata checks follow. Full retry evidence:
`009-integrationTest-s3-object-storage/runtime-validation-retry-2.md`.

### Administrative disposition of 010–013 (no execution)

The current user decision is **stop without remediation or bypass**. No retry of 009,
dependency rewrite or separate dependency remediation is authorized. The earlier
NEEDS_INPUT wording above and in 009's preserved evidence is historical; this disposition
requires no question or NEEDS_INPUT escalation. Scope, gates and approved task dependencies
are unchanged. Tasks 001–008 remain success; 009 remains failed (blocked validation).

| Task | Actual dependency-evaluation timestamp (not task start) | Direct dependency blocker |
|---|---|---|
| 010 | 2026-12-11T11:57:50.1632452+05:30 | 009 requires PASS; persisted failed |
| 011 | 2026-12-11T11:57:50.1724257+05:30 | 010 not started/passed; 001 remains success |
| 012 | 2026-12-11T11:57:50.1751693+05:30 | 011 not started/passed |
| 013 | 2026-12-11T11:57:50.1756882+05:30 | 012 not started/passed; 001 remains success |

All four are **BLOCKED-WITHOUT-ATTEMPT**, serialized as `pending` because the existing
schema has no `blocked` status. Their timeline start/finish/elapsed cells remain empty:
no attempt or active-work duration is asserted. `goalStatus` is not added to tasks.json.

009's attempt durations remain 00:02:04.7357318 + 00:03:24.1978449 =
**00:05:28.9335767**, excluding the gap. Its Release solution `-warnaserror` build
failed with 53 NU1903 errors for Microsoft.AspNetCore.Mvc.NewtonsoftJson 11.0.0 and
Microsoft.Bcl.Cryptography 10.0.2. No tests executed; all 18 TC-S3 cases remain
unexecuted and live SeaweedFS remains unverified. No 009 evidence/status is changed.

This administrative action only updates this existing timeline and `.metadata/tasks.json`
and `.metadata/summary.json`. No migration, build, tests, dependency remediation, other
application validation, SDK invocation or VCS operations are performed. Existing application,
project, skill, infrastructure and sample edits (including aks and k3d) are untouched.
Azure defaults/support, R4-only Azure Local scope and all rulebook security constraints
remain binding; no dependencies/fallbacks, secrets, TLS bypasses or SDK upgrades are added.

Administrative wall-clock start (tracking capture): **2026-12-11T11:57:19.9803539+05:30**.
Administrative finish after disposition preparation and metadata readback:
**2026-12-11T11:58:36.4245671+05:30**; elapsed **00:01:16.4442132**.
Final timestamp serialization follows this capture. These values are administrative
wall-clock accounting only, not task-attempt or active-work time.

## Open Questions & Questionnaire

- [x] Q: Scope? → A: The R4 host only (`scope.md`).
- [x] Q: Mode? → A: Azure and Azure Local. Keep Azure, add Azure Local selected by configuration;
  the default configuration keeps Azure behavior.
- [x] Q: Integration testing? → A: Yes, after each port, with mocked dependencies.
- [x] Q: Infrastructure, deployment or containerization? → A: No. Code migration only.
- [x] Q: Git? → A: Don't commit or push without explicit confirmation. Stay on the current
  branch and leave changes uncommitted.
- [x] Q: Order? → A: The user's order (see Deviations, item 2).

See `rulebook-compliance.md` for how each rule is covered.
