# Task011 post-migration mapping — executed attempt 2

Source: re-frozen TC-SQL001–010; see refreeze-20261211/history.md for two
traceable fixture corrections. Exactly10 Facts, one perTC; no extra generated
test methods. Location of every method below:
`test/Microsoft.Health.Fhir.R4.Tests.Integration/AzureLocal/SqlServerContainerPostMigrationIT.cs`.

All rows load `expectations/sql/connection.expected.json`. All except009 load
`configuration/sql.overlays.json` and its named row's `baseFile` via the existing
loader (process environment; base then unset/set).003/010 materialize the frozen
`inputs/credentials/mounted-files.json`;005/006/007 and other failure rows also
use that same fixture for the rulebook's common platform site-CA prerequisite.
No inline topology, credentials, data or reimplemented production selection.
No real/testcontainer dependencies. All rows use mock store/search/hosted-service
and external transport boundaries; production SQL builder is retained.

| TC | Method | Declared entry / actual trigger pseudocode | Overlay / config source | Cleanup | Forbidden trigger? |
|---|---|---|---|---|---|
| TC-SQL-001 | TcSql001_AzureManagedIdentity | EP11: host.Services.GetRequiredService&lt;ISqlConnectionBuilder&gt;().GetSqlConnection() | azure-msi / azure.base.env.json | closed connection + host disposal, environment restore/verify | No |
| TC-SQL-002 | TcSql002_SecretConnectionString | EP11: same production public interface | local-connection-string-sql-login / azlocal.base.env.json | same | No |
| TC-SQL-003 | TcSql003_RadiusParts | EP11: same production public interface | local-parts / azlocal.base.env.json; mounted-files | same + temporary files disposal | No |
| TC-SQL-004 | TcSql004_MissingLoginOrDatabase | EP1: Program.CreateWebHostBuilder(...).UseTestServer().Build() | missing-password/missing-database; task metadata substeps unset SQL_USERNAME/CONNECTION_SQL_HOST on existing local-parts row | failure-chain observation, files disposal, environment restore/verify | No |
| TC-SQL-005 | TcSql005_SpecialPassword | EP11: same production public interface | local-parts-special-password / azlocal.base.env.json | connection/host/files disposal, environment restore/verify | No |
| TC-SQL-006 | TcSql006_UnencryptedTransport | EP1: production host Build() | local-parts-tls-optional | files disposal, environment restore/verify | No |
| TC-SQL-007 | TcSql007_InvalidPort | EP1: production host Build() | local-parts-bad-port | same | No |
| TC-SQL-008 | TcSql008_ConflictingShapes | EP1: production host Build() | local-parts-with-connection-string | same | No |
| TC-SQL-009 | TcSql009_MissingEverything | EP1: production host Build() | azlocal.base.env.json, unset SqlServer__ConnectionString | environment restore/verify | No |
| TC-SQL-010 | TcSql010_SchemaParity | EP1: production local + Azure host Build(); resolve IHostedService without Start | local-parts and azure-msi with identical three schema flags | hosts/files disposal, environment restore/verify | No |

Pre-generation trigger audit: all10 rows use their declared public entry point.
Assertion audit: every frozen effective property/options/negative is checked;
unknown reflected property fails rather than being ignored. Failure types,
required/forbidden message text and nondisclosure are checked.001 additionally
asserts exact enum8 and rejects7; raw configured Azure string is unchanged at
options binding (driver canonicalization is not authentication normalization).
010 compares only newly observed SQL hosted-service records for each host,
not the composer's cumulative queue. No host starts SQL services or opens SQL.
All10 ran and passed; real protocol/schema/TLS remains UNVERIFIED.
