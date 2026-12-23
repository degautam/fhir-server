# Task010 verification report — SUCCESS under approved offline criteria

Only task010 executed. Its authoritative criteria are strict build, new unit
tests, and passing unit tests; each is independently verified below.
No task011 SQL integration cases were implemented or marked passed.
Task009 success is accepted; historical blocked010 summaries are obsolete.

## Timing

Actual first clock capture **2026-12-11T13:57:36.1451870+05:30**, persisted in
attempt1.md before implementation/build execution. One continuous task attempt;
the build/test corrections below are validation iterations, not separate task
restarts. Actual finish after integrity/schema/TRX/persistence readback:
**2026-12-11T14:17:06.8342465+05:30**. Elapsed wall-clock **00:19:30.6890595
(1170.6890595s)**. Cumulative010 **1170.6890595s**, one attempt, excluding gaps.
Only final timing serialization/readback follows this finish checkpoint.
Earlier010 entries were blocked-WITHOUT-attempt, with no active duration.
Task009 cumulative **4029.1653955s** and its attempt3 reported772.417s
uncertainty are unchanged. Latest009attempt6 **530.7256976s**, from
**2026-12-11T13:14:55.2446594+05:30** to **2026-12-11T13:23:45.9703570+05:30**.
No gaps or prior task times are counted as task010 work.

## Changes and intended contract

`SqlServerContainerConfiguration.ReadConnectionString` validates local settings
before Startup composes any services. Radius connection `sql` supplies
CONNECTION_SQL_HOST/PORT/DATABASE/TLS; SQL_USERNAME/PASSWORD come from an on-site
Kubernetes Secret via containerEnvFromSecrets. SSL_CERT_FILE must be supplied.
No actual endpoints or credentials were added to committed settings.

- Any native/Radius SQL setting selects validation, including partial/blank
  settings; absent native settings preserve the existing string-only path.
- Local mode requires DataStore=SqlServer, all parts and TLS=required.
  Port1–65535; DNS/IPv4 host with no scheme/instance/embedded port.
- Reject both connection shapes, obsolete managed-identity overrides, and
  application login sa. Recipe CONNECTION_SQL_USERNAME is not used as app login.
- SqlConnectionStringBuilder safely quotes passwords, preserving special
  characters and trailing spaces. Encrypt=Mandatory (True),
  TrustServerCertificate=False, IntegratedSecurity=False, no Authentication
  keyword, AccessToken or callback. No token request or fallback.
- Failure messages contain setting names, never supplied values or nested
  driver exceptions. No new logging or credential construction.
- Shared.Web binds the original SqlServer options, replacing only the local
  ConnectionString. Azure and legacy Secret-delivered strings are unchanged.
  Schema initialization/creation/update flags and registration shape retained.

**SQL Server2025+ is required** by checked-in vector types even with semantic
search disabled. No SQL, schema/migration files, initialization algorithms,
queries or indexes changed; no new query-performance impact is claimed.
No SchemaManager tool change, package/SDK upgrade, default-config edit,
deployment, image operation or resource change was performed.

Platform handoff: a non-sa application login with appropriate runtime rights;
if automatic schema creation/updates are enabled, grant the corresponding
schema/database rights or use the existing separate setup process and disable
those options deliberately. Platform owns SQL image/version pinning, storage,
backups/HA, certificate installation and readable site CA via SSL_CERT_FILE.
Application code does not install CA material or bypass validation.

## Exact direct validation commands

Working directory `C:\workspaceprnew\fhir-server`. All direct build/test commands
used the following process PATH prefix and exact executable. `--version`
returned **11.0.100**. No SDK guard/global.json edit, warning suppression,
dependency installation, explicit restore, assertion relaxation or skip added.

```powershell
$env:PATH="$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" --version
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build Microsoft.Health.Fhir.sln --configuration Release --no-restore -warnaserror -v:q
```

| Direct complete-solution build | Result | Duration | Actual finish (+05:30) |
|---|---|---|---|
| Before writing tests | PASS,0 warnings/errors,exit0 |139.53s|2026-12-11T14:05:33.5411279|
| First build with tests | FAIL,SA1513,exit1 |14.34s|2026-12-11T14:07:32.5369577|
| Blank-line fix | PASS,0 warnings/errors,exit0 |13.19s|2026-12-11T14:07:59.1854239|
| New-test trait/expectation fix | PASS,0 warnings/errors,exit0 |11.73s|2026-12-11T14:09:09.2684253|
| Final,after validation | PASS,0 warnings/errors,exit0 |10.00s|2026-12-11T14:12:51.9181844|

Every test below used this exact template; the table supplies the exact `$p`,
`$minimum`, and `$suffix`. No filters for the full unit projects.

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" test --project $p --configuration Release --no-build --minimum-expected-tests $minimum --results-directory TestResults -- @filters --report-trx --report-trx-filename "010-attempt1-$suffix.trx"
```

| Alias | Exact `$p` |
|---|---|
| SqlServer |src/Microsoft.Health.Fhir.SqlServer.UnitTests/Microsoft.Health.Fhir.SqlServer.UnitTests.csproj|
| Web |src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj|
| Api |src/Microsoft.Health.Fhir.Api.UnitTests/Microsoft.Health.Fhir.R4.Api.UnitTests.csproj|
| Core |src/Microsoft.Health.Fhir.Core.UnitTests/Microsoft.Health.Fhir.Core.UnitTests.csproj|
| Azure |src/Microsoft.Health.Fhir.Azure.UnitTests/Microsoft.Health.Fhir.Azure.UnitTests.csproj|
| Integration |test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj|

| Alias/suffix |minimum|Selected|Passed|Failed|Skipped|Exit|
|---|---:|---:|---:|---:|---:|---:|
|SqlServer/SqlServer-final|1685|1685|1685|0|0|0|
|Web/Web-final|138|138|138|0|0|0|
|Api/Api|1922|1922|1922|0|0|0|
|Core/Core|1842|1842|1842|0|0|0|
|Azure/Azure|249|249|239|0|10 existing|0|
|Integration/Integration-regression-final|97|97|97|0|0|0|
|SqlServer/SqlServer (first)|1685|1685|1684|1|0|2|
|Web/Web (first)|138|138|137|1|0|2|
|Integration/Integration-regression (first)|97|0|0|0|0|9|

Final unique suites: **5933 selected,5923 passed,0 failed,10 unchanged skips**.
New focused tests: SQL27/27 and Web4/4 = **31/31 passed**, independently counted
from TRX UnitTestResult elements. TRX writer emits no ResultSummary counters,
so those elements, not missing counters, are the readback evidence.
Existing full Core remains1842/1842, preserving009's successful repairs.
The97 mocked integration cases include existing S3, not new SQL011 tests.

Final Integration `@filters` (separate OR trait arguments, unchanged97 minimum):
```powershell
--filter-trait 'Category=S3ObjectStorage' --filter-trait 'Category=TelemetryOtlp' --filter-trait 'Category=KeycloakAuthentication' --filter-trait 'Category=ServiceCredentials' --filter-trait 'Category=SecretsConfiguration'
```
Initial Integration filter was the incorrect single argument:
```powershell
--filter-trait 'Category=TelemetryOtlp|KeycloakAuthentication|ServiceCredentials|S3ObjectStorage|SecretsConfiguration'
```
It selected zero, failed the nonzero gate, and is NOT counted passed.

### Validation corrections, not waived failures

1. New test helper needed one blank line (SA1513); fixed, no analyzer suppression.
2. Existing SQL assembly guard caught missing Category on the new class.
   Added existing DataSourceValidation trait; guard and old tests untouched.
3. New Azure-twin test incorrectly assumed SqlClient MSI/ManagedIdentity enum
   equivalence based on frozen explanatory prose. Actual driver distinguishes
   them. New test now asserts exact configured authentication value parsed
   independently, preserving the intended Azure contract. Frozen files unchanged.
4. Corrected the OR CLI syntax after zero selection; minimum97 unchanged.

## Tool checks, static review, and limitations

- Mandatory build tool was invoked first: reports86/86 projects succeeded,
  Release137.07s. It exposes no command/executable proof. This opaque tool
  operation is NOT evidence of the mandated executable/PATH contract; the five
  direct strict commands above provide that evidence. Tool-internal restore/
  executable details cannot be attested.
- CVE tool for SqlClient, SqlClient.Extensions.Azure, Health.SqlServer and
  Health.SqlServer.Api failed `TypeError: fetch failed`. **CVE status UNVERIFIED,
  not passed**; no dependencies changed and no security/CVE task introduced.
- Mandatory test tool exposes a hardcoded bare `dotnet test "<SQL project>"
  --framework net11.0 --verbosity normal --no-build`; it failed looking for
  bin/Debug/net11.0/...exe (not built). This wrapper is incompatible with the
  mandated executable and validated Release configuration. It is NOT counted
  as a test pass or rerun with relaxed settings. Actual required unit-test gate
  passes via the independently verified exact Release commands above.
- Consistency tool returned an empty diff, not an automated equivalence pass.
  Manual review of the two production files against the read-before-edit code:
  Startup adds early validation and passes the optional native string to the
  existing SQL bind callback; no-native branch retains old validation and
  AddSqlServer path. New reader has no SDK client, token code, fallback, SQL or
  mutation of IConfiguration. No unrelated behavior issue found (0critical/
  0major/0minor in task010-scoped manual review).
- Completeness tool only returned guidelines; appmod-search-file was actually
  used for dependencies, legacy imports/APIs/auth, old settings and local-path
  unsafe patterns. Existing Azure packages/defaults are deliberately retained,
  per binding both-target rulebook, not deleted to satisfy generic guidance.
  SQL import job's Azure.Identity reference is an existing exception catch,
  not native SQL credential construction. Shared Startup's semantic embedding
  raw connection access belongs to the existing disabled semantic-search path.
- Native reader unsafe-pattern search returned **[]**:
  `using Azure\.|database\.windows\.net|AccessToken\s*=|AccessTokenCallback\s*=|TrustServerCertificate\s*=\s*true|Authentication\s*=`.
  Positive builder/password/CA/encryption pattern finds only the new reader.
  No new secret, full password-bearing connection string, Azure endpoint or
  committed setting. Test secrets are generated synthetic values.

### Non-destructive availability checks

```powershell
Get-Command docker,sqlcmd -ErrorAction SilentlyContinue
docker version --format '{{.Server.Version}}'
Get-NetTCPConnection -State Listen -LocalPort 1433 -ErrorAction SilentlyContinue
```
Docker/sqlcmd installed, but Docker reports missing dockerDesktopLinuxEngine
named pipe and no1433 listener was returned. No service/container was started,
no credential or shared database probed. **Real SQL2025 engine, login, wire TLS,
site-CA validation and schema execution remain UNVERIFIED** under the explicit
offline/mocked plan. Closed production SqlConnection tests establish binding
and no token/callback, not live protocol/authentication. Azure wire MI also
UNVERIFIED; its configuration and existing unit behavior remain green.

## Scope integrity and changed paths

Task010 application edits (only4 files):
- `src/Microsoft.Health.Fhir.SqlServer/Registration/SqlServerContainerConfiguration.cs` — new.
- `src/Microsoft.Health.Fhir.Shared.Web/Startup.cs` — minimal wiring atop preexisting001–009 edits.
- `src/Microsoft.Health.Fhir.SqlServer.UnitTests/Registration/SqlServerContainerConfigurationTests.cs` — new27 cases.
- `src/Microsoft.Health.Fhir.R4.Web.UnitTests/StartupSqlServerContainerTests.cs` — new4 cases.

Task010 tracking:
- `.github/modernize/azure-local-r4-remaining-ports/010-transform-azure-sql-to-sql-server-container/attempt1.md`
- same directory `plan.md`, `progress.md`, `verification-summary.md`, `summary.md`.
- parent `plan.md` (Execution Timeline only).
- parent `.metadata/tasks.json` (010 only; no goalStatus).
- parent `.metadata/summary.json` (010 only).

Final persisted task010 criteria and summary010 entry validate against the
installed schemas (task base/transform properties composed because the
installed allOf branches independently disallow each other's properties).
No installed schema changed. All final TRX results independently verified.

Runner-written evidence (9 files, earlier failures preserved):
- `TestResults/010-attempt1-Api.trx`
- `TestResults/010-attempt1-Azure.trx`
- `TestResults/010-attempt1-Core.trx`
- `TestResults/010-attempt1-Integration-regression.trx`
- `TestResults/010-attempt1-Integration-regression-final.trx`
- `TestResults/010-attempt1-SqlServer.trx`
- `TestResults/010-attempt1-SqlServer-final.trx`
- `TestResults/010-attempt1-Web.trx`
- `TestResults/010-attempt1-Web-final.trx`

Preexisting unrelated changes were not inventoried through a branch/status
query (coordinator delegation forbids branch queries); no whole-worktree diff
is represented as task010 work. All edits were targeted and old content read.
Startup and parent tracking already contained earlier work and were preserved.
No source from001–009, existing tests, Azure defaults/templates, sample AKS/k3d,
package manifests, SDK guard or global.json was edited by task010.

Protected fingerprints before/after validation match:
- frozen35 files, sorted per-file SHA256 concatenation hashed as UTF8:
  `269BA622BECF0D78BE7677C8A1D7BF46C58FF53C962BD171A8DA736DA372BDAA`.
- global.json `B60392E97318D5F619B2A61DC36CCDE229AAE0D73E2C6BD445EF7E3321B67BA2`.
- Directory.Packages.props `E6C1913B07404494FB5BAA7A2DA0452F83897EC257A039F20D2CEFBB965E2E90`.
- normalized JSON fingerprints of all non010 task objects match initial capture.
 009 remains success, including exact4029.1653955s cumulative/attempt3 uncertainty.

No branch change, commit, push, stash, discard/reset, deployment or downstream
execution. No credentials or platform decisions are needed for task010's
approved offline criteria. Tool limitations above are disclosed, not passes.
Stop after010; tasks011–013 retain their existing status.
