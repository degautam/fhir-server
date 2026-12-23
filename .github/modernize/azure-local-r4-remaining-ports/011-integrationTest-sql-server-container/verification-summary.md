# Task011 — SUCCESS (approved offline acceptance)

Only task011 executed in this attempt. Prerequisites001–010 remain success,
not re-executed as tasks or rewritten.012–013 not started. Existing branch
`users/degautam/azure-local-port` retained; no VCS mutation or commit.
Every required SQL case actually ran: **10 passed,0 failed,0 skipped**.
Full combined mocked integration **107/107** also passed in one process.
Real SQL Server2025+ schema initialization/login/site-CA wire TLS remains
**UNVERIFIED**, not an offline prerequisite.

## Formal baseline rationale and history

The user explicitly authorizes necessary scoped formal baseline correction.
Followed verify-test-baseline step8 and create-test-baseline steps6–7:
unfreeze → amend → re-validate → re-freeze. See
[history and archived artifacts](refreeze-20261211/history.md).
Original001 baseline/probe history and attempt1 report retained, not rewritten.

1. **TC-SQL001:** unchanged Azure input is `ActiveDirectoryMSI`.
   Official SqlAuthenticationMethod definition lists MSI=8, ManagedIdentity=7.
   The erroneous expected enum7/equivalence prose is corrected to exact enum8.
   Tests explicitly reject7, compare all frozen effective properties, and
   check the original connection string unchanged at bound options. SqlClient
   canonicalizing `Server` to `Data Source` is not authentication normalization.
   No production behavior, FHIR authorization, authentication or Azure default
   changed. No accepting either enum or changing the Azure input.
2. **TC-SQL005:** actual execution exposed another impossible fixture:
   RANDOM expansion produced148 characters, exceeding SqlClient's128 limit.
   A second documented scoped cycle replaces only that overlay's password with
   a maximum-valid128-character input. All required special characters, trailing
   space and three injection keywords remain. Exact environment-password
   equality, Mandatory TLS, no trust bypass and NotSpecified auth remain strict.
   No runtime truncation, random-rule bypass, weakened expectation or new case.

Official source read:
https://learn.microsoft.com/en-us/dotnet/api/microsoft.data.sqlclient.sqlauthenticationmethod?view=sqlclient-dotnet-7.1
(`Alias` in its description is semantic, not numeric equality).
Rulebook/FHIR/security semantics require preserved Azure sign-in and independent
unchanged FHIR resource authorization, not rewriting the database auth enum.

Machine gate PASS:35 frozen files; exactly the two enumerated files changed,
other33 byte-identical. Reconstructed before manifest reproduces historical
aggregate **269BA622BECF0D78BE7677C8A1D7BF46C58FF53C962BD171A8DA736DA372BDAA**
(SHA256 of concatenated uppercase per-file SHA256, sorted paths).
Full before/after manifests and original/amended byte copies are archived.
All10 SQL cases have complete required fields and existing fixture references;
SQL10/total71 cases, entry points and all-mock infra decisions unchanged.
Re-frozen artifacts stayed byte-identical throughout final execution/readback.
New aggregate **F41627A033084905462AE6FCD509DF972D054D6FD31F5C4EB14C4AF6378C925D**;
all linked test-output fixtures also match their frozen after bytes.

## Implementation and per-TC Runtime Execution Evidence

Production `Program.CreateWebHostBuilder`/`Startup`/configuration/DI/security
registrations and `DefaultSqlConnectionBuilder` run unchanged. The composer's
new opt-in flag retains that builder only for SQL cases; default false preserves
prior suites. Store/search, SQL hosted-service execution and external transports
remain substituted per the frozen table. Connections are constructed but never
opened. No host starts SQL workers. Authentication/authorization remain enabled,
with no replacement handlers. No SQL query/schema/index changes or performance
claim; live execution plans are not verified.

Exactly10 Facts map one-to-one to TC-SQL001–010 in
[post-migration-plan.md](post-migration-plan.md). The following dependencies are
**mock for every row**: SQL store/search/hosted execution, HTTP/issuer/IMDS,
Blob, Cosmos (not registered locally), telemetry and mounted platform CA.
No real or testcontainer row; no credentials or external service required.

| TC | Runtime observations / positive and negative checks | Result |
|---|---|---|
|001|Production builder, exact configured Azure auth8 (not7), full effective properties/options, Closed, no token/callback/outbound acquisition|PASS|
|002|Existing Secret-delivered SQL string, exact generated password, TLS, no Entra/token/callback/disclosure/Cosmos|PASS|
|003|Radius SQL parts, app login not recipe sa, environment password, verified-TLS settings, native auth/options, no credential/IMDS/Cosmos|PASS|
|004|Missing password/database plus metadata's missing-user/server substeps; production startup throws InvalidOperationException naming setting only; no connection/outbound/credential fallback|PASS|
|005|Maximum-valid special password round-trips exactly incl trailing space, all effective properties, injection does not alter TLS/trust/auth|PASS|
|006|TLS optional rejected at production startup naming CONNECTION_SQL_TLS, no unsafe connection/outbound|PASS|
|007|Non-numeric port rejected naming CONNECTION_SQL_PORT without bad value, no outbound|PASS|
|008|Both shapes rejected naming host and connection-string setting, neither value disclosed, no outbound|PASS|
|009|No SQL shape retains startup failure naming SqlServer:ConnectionString, no outbound|PASS|
|010|Three schema flags bound identically; nonempty SQL hosted-service type sets equal across local/Azure hosts, records scoped to each host, none started/no outbound|PASS|

All local connection cases also assert null AccessToken/AccessTokenCallback,
NotSpecified auth, no integrated security, no constructed Azure credentials or
Azure-Identity events, no Cosmos initializer/initialization and no Key Vault
client/credential. Process-wide HTTP/SqlClient-open and substituted-boundary
tripwires remain zero. Logger/exception-chain nondisclosure and per-test whole
process environment restore/verification remain in force. Existing107-case
run additionally checks earlier security/provider/environment isolation.

## Exact validation commands and counts

Working directory: `C:\workspaceprnew\fhir-server`. Every build/test used:

```powershell
$env:PATH="$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" --version # 11.0.100
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build Microsoft.Health.Fhir.sln --configuration Release --no-restore -warnaserror -v:q
```

Solution build iterations (one continuous attempt):
pre-test-authoring PASS17.54s; first authored-test compile FAIL78.39s with
SA1515/SA1513/xUnit2031; fixed formatting and used Assert.Single predicate
overload, no suppression. Subsequent strict builds PASS10.52s,9.65s,6.41s;
final PASS**8.50s,0 warnings,0 errors**. No SDK/global.json/audit/guard/
warnings-as-errors change, dependency edit, install or explicit restore.

Every test command uses this exact template; table gives concrete variables:

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" test --project $p --configuration Release --no-build --minimum-expected-tests $minimum --results-directory TestResults -- @filters --report-trx --report-trx-filename "011-attempt2-$suffix.trx"
```

| Alias | Exact `$p` |
|---|---|
|SqlServer|src/Microsoft.Health.Fhir.SqlServer.UnitTests/Microsoft.Health.Fhir.SqlServer.UnitTests.csproj|
|Web|src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj|
|Api|src/Microsoft.Health.Fhir.Api.UnitTests/Microsoft.Health.Fhir.R4.Api.UnitTests.csproj|
|Core|src/Microsoft.Health.Fhir.Core.UnitTests/Microsoft.Health.Fhir.Core.UnitTests.csproj|
|Azure|src/Microsoft.Health.Fhir.Azure.UnitTests/Microsoft.Health.Fhir.Azure.UnitTests.csproj|
|Integration|test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj|

|Alias / suffix|minimum|Selected|Passed|Failed|Skipped|Exit|
|---|---:|---:|---:|---:|---:|---:|
|SqlServer / SqlServer|1685|1685|1685|0|0|0|
|Web / Web|138|138|138|0|0|0|
|Api / Api|1922|1922|1922|0|0|0|
|Core / Core|1842|1842|1842|0|0|0|
|Azure / Azure|249|249|239|0|10 existing|0|
|Integration / SqlServerContainer-initial|10|10|6|4|0|2|
|Integration / SqlServerContainer-final (historical filename; not final status)|10|10|9|1|0|2|
|Integration / SqlServerContainer-refrozen|10|10|10|0|0|0|
|Integration / Integration-regression|107|107|107|0|0|0|
|Integration / SqlServerContainer-verified (final)|10|10|10|0|0|0|

Unit suites: no filters (`@filters=@()`). SQL runs:
`@filters=@('--filter-trait','Category=SqlServerContainer')`.
Combined107 uses these separate OR arguments (not a single expression):

```powershell
--filter-trait 'Category=SqlServerContainer' --filter-trait 'Category=S3ObjectStorage' --filter-trait 'Category=TelemetryOtlp' --filter-trait 'Category=KeycloakAuthentication' --filter-trait 'Category=ServiceCredentials' --filter-trait 'Category=SecretsConfiguration'
```

Final unique suites: **5943 selected,5933 passed,0 failed,10 unchanged skips**.
This is5836 unit selections (5826pass/10skip) plus107 integration passes;
standalone SQL reruns are not double-counted. TRX UnitTestResult elements are
the evidence (this runner omits ResultSummary counters); no unrun test is passed.

### Diagnosed and fixed iterations

- Initial runtime6/10: three rows missed the common platform SSL_CERT_FILE
  prerequisite; production correctly rejected them. Setup now materializes the
  already-frozen synthetic site CA, no new fixture or TLS relaxation.
- Initial001 failure: extra raw returned-string equality rejected SqlClient
  keyword canonicalization. Frozen contract requires parsed properties, not
  keyword spelling; exact raw Azure input is now checked at options binding,
  while returned auth enum8 and every frozen property are still checked.
- Second runtime9/10: TC005's148-character generated password invalid; formal
  second re-freeze described above. No failing assertion disabled or weakened.
- Freeze reporting-helper failures: PowerShell switch default serialized null
  before hashes; rebuilt from preserved first manifest and original byte copies.
  Windows cp1252 read then failed on UTF-8; explicit UTF-8 full gate passed.
  These were helper errors, not test passes/failures or baseline drift.
- Initial scoped summary schema readback rejected one201-character follow-up;
  shortened only task011 text, then repeated validation. Historical unrelated
  summary-schema defects are not repaired by rewriting earlier task entries.

## Additional checks / limits

- CVE tool invoked for SqlClient, Extensions.Azure, Health.SqlServer and
  Health.SqlServer.Api: **fetch failed; UNVERIFIED, not passed**. No dependency
  change or security/CVE task introduced. Existing patched
  NewtonsoftJson11.0.1/Bcl.Cryptography10.0.16 preserved.
- Consistency tool returned empty diff, not automated equivalence evidence.
  Manual review of the three task011 code changes finds0critical/0major/0minor:
  category constant only; opt-in false preserves default boundary replacement;
  new tests retain real production selection and all strict frozen assertions.
  No production SQL/sign-in/FHIR logic changed.
- Completeness tool returned guidelines only. Actual appmod-search-file searches
  covered old dependencies, Azure imports/APIs/auth, SQL config and TLS. Hits:
  retained both-target Azure package references, unchanged Startup selection,
  existing import AuthenticationFailedException catch, SQL health CMK reporter,
  and required native TLS builder. Read/confirmed scoped paths; no incomplete
  task011/local-path migration found. Rulebook overrides generic cloud-only
  package-removal guidance; no Azure implementation is deleted.
- Build/test wrappers cannot attest or express the required exact executable/
  PATH and Release MTP arguments (the prior wrapper used bare dotnet/Debug).
  They were not used as acceptance evidence; actual commands above are the
  strict build/test gates, not an unexecuted or opaque tool result.
- Protected `global.json` SHA256:
  B60392E97318D5F619B2A61DC36CCDE229AAE0D73E2C6BD445EF7E3321B67BA2.
  Directory.Packages.props:
  E6C1913B07404494FB5BAA7A2DA0452F83897EC257A039F20D2CEFBB965E2E90.
  All prior timezone/collection/provider isolation fixes untouched; full units/
  combined integrations freshly pass. Non011 task/summary objects checkpointed
  for final semantic integrity readback. Historical009 cumulative4029.1653955s
  and attempt3 uncertainty;010 elapsed1170.6890595s unchanged.
- Live SQL2025+ schema/login/TLS with the site's CA, platform Secret delivery,
  real Azure twin token acquisition, Kubernetes/Radius, disconnected restart:
  **UNVERIFIED**. No deployment/image build/cluster/shared-service mutation,
  destructive cleanup or process-name kill. No task012/013 work or commits.

## Changed files (this attempt only)

- `src/Microsoft.Health.Fhir.Tests.Common/Categories.cs`: category constant.
- `test/Microsoft.Health.Fhir.R4.Tests.Integration/SecretsConfiguration/R4HostComposer.cs`:
  default-false production SQL builder preservation seam.
- `test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/SqlServerContainerPostMigrationIT.cs`:
 10 mapped acceptance methods, helpers/assertions.
- Frozen `test-cases/testdata/expectations/sql/connection.expected.json` and
  `test-cases/testdata/configuration/sql.overlays.json`: formal corrections only.
- Task011 `attempt-2-start.md`, `attempt-2-timing.json`, `plan.md`, `progress.md`,
  `post-migration-plan.md`, this report; `refreeze-20261211/` contains history,
  original attempt1 report, before/after fixture copies, three manifest snapshots
  and protected non011-object checkpoint. Generated TRXs:
  `TestResults/011-attempt2-*.trx`.
- Parent `plan.md` Execution Timeline; `.metadata/tasks.json` task011 status/
  taskSummary only; `.metadata/summary.json` task011 only, schema-shaped
  goalStatus10executed/10passed/0failed. No goalStatus added to tasks.json.

## Timing

Attempt2 actual start **2026-12-11T14:34:37.7677775+05:30**, persisted first in
attempt-2-start.md. Actual end after final report/TRX/schema/integrity readback:
**2026-12-11T14:53:02.7963105+05:30**. Wall-clock **00:18:25.0285330
(1105.0285330s)**. Machine timing artifact:attempt-2-timing.json.
Attempt1 retained separately:2026-12-11T14:18:53.4648180+05:30 through
2026-12-11T14:24:40.2482587+05:30, **346.7834407s**.
**Cumulative0111451.8119737s** =attempt1346.7834407s +attempt21105.0285330s.
Only continuous attempt wall-clock durations are summed; gaps excluded.
No invented active-work duration. Only final timing serialization/readback
follows this checkpoint.

Final readback: all10 TRX artifacts match actual counts;10distinct final SQL
IDs executed; frozen35/linked output and protected SDK/package hashes match.
Non011 task/summary objects unchanged. Corrected task011 composed summary and
integrationTestGoalStatus schema PASS. Whole historical summary has43 unrelated
existing schema findings; these are preserved, not called a whole-file schema
pass or repaired by rewriting earlier task entries. goalStatus remains only in
summary.json. Stop after011; no commit or012/013 execution.
