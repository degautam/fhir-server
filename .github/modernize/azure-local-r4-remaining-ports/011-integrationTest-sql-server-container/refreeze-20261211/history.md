# TC-SQL001 formal correction / re-freeze

Authority: user's task011 execution request on 2026-12-11 explicitly authorizes
the necessary scoped formal baseline correction. No approval inferred from a
test result. Mechanism: verify-test-baseline step8 and create-test-baseline
steps6–7: unfreeze → amend → re-validate → re-freeze.

## Intended contract and diagnosis

TC-SQL001's title, description, trigger and Azure base require the template's
`Authentication=ActiveDirectoryMSI` to reach SqlClient unchanged. Azure support
and FHIR/resource-level authorization must remain unchanged; database sign-in
selection must not rewrite the host's FHIR security contract.
Production Startup and AddSqlServerConnection preserve this existing
connection-string path. The local native-login selector affects only configured
Radius/native settings. No production repair or authentication normalization
is warranted.

The original expectation incorrectly inferred numeric enum equality from the
driver's description of MSI as an alias. Microsoft Learn's official definition
lists ActiveDirectoryManagedIdentity=7 and ActiveDirectoryMSI=8:
https://learn.microsoft.com/en-us/dotnet/api/microsoft.data.sqlclient.sqlauthenticationmethod?view=sqlclient-dotnet-7.1
(read 2026-12-11). Same sign-in semantics do not imply enum equality.
Attempt1's installed abstraction enum diagnostic independently found8 !=7.
Attempt2 integration must assert enum8 exactly, not either value or a normalized
string, and preserve the original configured Azure string.

## Scoped unfreeze and amendment

Only testdata/expectations/sql/connection.expected.json is unfrozen.
Before artifact: before/connection.expected.json (byte copy), SHA256
0177DB8377AA517F3C5BDCB27AEFEB73ACEDBFEFC8413E6D9428E54C450340AA.
Change: azure-msi.effective.Authentication enum7 spelling → enum8 spelling;
correct the two erroneous equivalence/probe-history prose claims. Original
001 summary/probe history is retained, not rewritten.
At this first correction: no input, TC definition, fixture topology, infra
decision or non-SQL expectation changes. No production behavior changes or
weakened assertions.

## Re-validation / re-freeze gate

create-test-baseline step6: all ten SQL cases retain unique IDs, categories,
entry-point types/identifiers, concrete triggers, preconditions, exact expected
responses, resource/negative checks and existing data references. Every SQL
fixture reference exists. EP1 startup and EP11 production builder coverage
remain; invalid configuration stops before a connection is constructed.
All dependencies remain mock; schema/TLS wire behavior remains UNVERIFIED.
No test count change (SQL10; total71); no new cases or fixtures.
The amended expected enum now agrees with the unchanged input AND official
definition, without accepting enum7. Gate PASS; bundle re-FROZEN before executable
test generation. After artifact and full before/after manifests are retained
alongside this record. The final gate below supersedes the first manifest
after a second independently diagnosed fixture defect.

## Second necessary scoped cycle: TC-SQL005 invalid input size

Runtime iteration2 reached the real production DefaultSqlConnectionBuilder;
TC-SQL005 failed in SqlClient.SqlConnectionOptions.ValidateValueLength:
password length exceeds128. The frozen RANDOM materialization rule yields
148 characters (63-character sentinel plus85-character suffix). This is an
invalid SQL Server password, not a quoting regression or a live-service issue.
The user authorizes necessary scoped formal baseline repair and distinct
root-cause repairs within011. Apply the same formal cycle, not an inline
truncation, random-rule bypass, weakened assertion or production normalization.

Unfreeze only configuration/sql.overlays.json, retaining the original as
before/sql.overlays.json, SHA256
87A8C7E8BDB8431F8D523F30A80DAB7B6213F6F504029A10348443B0C360D87A.
Amend only TC-SQL005's generated password: use existing RANDOM:P syntax
(52-character sentinel with unchanged32 random hex), retain literal
Trust Server Certificate=True and Encrypt=False, use Authentication=SqlPassword,
and omit two redundant delimiters around the quotes. Expanded length is exactly
128, the maximum valid length enforced by the installed driver. All required
special inputs remain: semicolons, equals, single/double quotes, both non-ASCII
characters, trailing space and all three injection keywords. Authentication
injection would still change NotSpecified to SqlPassword if quoting were broken.
The expected exact environment-password equality, Mandatory encryption,
TrustServerCertificate=false and NotSpecified authentication are unchanged.

Re-validate create-test-baseline step6: same10 SQL/71 total IDs, triggers,
assertions and all referenced files; no TC/spec/infra-table changes; no weakened
execution rule or sentinel materialization rule. No new test, scenario or
dependency. Gate PASS; re-FROZEN before next execution. Before/after manifests
now cover the two precisely enumerated fixture changes; iteration1's enum-only
manifest is retained separately. All other33 bundle files must remain identical.

## Shared platform precondition (no baseline edit)

The rulebook supplies SSL_CERT_FILE on every container. TC005/006/007 overlays
do not themselves set it; initial execution correctly failed before their
intended trigger validation. The tests now materialize the already-frozen
site-ca file and supply its path at setup for those rows as well. No TLS bypass,
new fixture or production validation change. SqlClient canonicalizes Server to
Data Source in its returned string; exact original input is asserted at the
bound options, while all frozen effective properties (including exact enum8)
are asserted at the returned connection. This is not authentication normalization.

Final machine freeze-check readback PASS: all35 after hashes stable, exactly
the two enumerated files differ, other33 byte-identical. The recovered original
manifest's uppercase per-file SHA256 concatenation reproduces the historical
aggregate269BA622BECF0D78BE7677C8A1D7BF46C58FF53C962BD171A8DA736DA372BDAA.
Thus no intervening bundle drift is hidden by the formal correction.
Reporting-helper iterations (not test failures): the PowerShell switch default
initially serialized null hashes for unchanged before entries; repaired from the
preserved first full enum-only manifest and original byte copies. Python's
Windows default cp1252 initially rejected UTF-8 fixture text; rerun explicitly
with UTF-8 passed the complete gate. No fixture changed to repair either helper.
