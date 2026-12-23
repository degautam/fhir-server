# Task010 implementation plan

Session `d6cab9ed-26a0-4878-8ec4-456fceee5d28`; .NET, R4/shared only.
Actual start: 2026-12-11T13:57:36.1451870+05:30 (persisted in attempt1.md).
Authoritative scope: parent plan.md, .metadata/tasks.json task010, six rulebook
files, SQL runbook checklist, project azure-sql-to-sql-server-container skill.
Task009 is successful; its live-service gap is not a task010 prerequisite.

## Contract and dependency order

1. Retain Microsoft.Data.SqlClient 7.1.2 and Health.SqlServer 13.0.5;
   no manifest change or restore is needed. Dependency-management KB loaded.
   Keep NewtonsoftJson11.0.1/Bcl.Cryptography10.0.16 and all prior fixes.
2. Add SQL-specific configuration reader in the SQL Server project. Any partial
   CONNECTION_SQL_* / SQL login settings must fail secret-safely rather than
   fall back. Require DataStore=SqlServer, host, port1–65535, database, TLS=required,
   app SQL_USERNAME/SQL_PASSWORD, SSL_CERT_FILE. Ignore recipe administrator
   username as a login source; refuse sa. Reject conflicting connection string
   and managed-identity options. Use SqlConnectionStringBuilder, mandatory
   encryption, certificate validation, no Authentication/token/callback.
3. Minimal Shared.Web Startup wiring: read/validate before service composition;
   bind existing options and override only ConnectionString for the local shape.
   Retain existing connection-string-only Azure and Kubernetes Secret paths and
   missing-string error. No committed configuration, schema, SQL query,
   migration, background-service, or SchemaManager changes.
4. Strict solution build before writing tests. Then add focused unit tests in
   existing SqlServer.UnitTests and R4.Web.UnitTests projects: successful native
   connection incl. hostile password round-trip; missing/invalid/conflicting
   settings with no values in exceptions; unchanged Azure path; bound schema
   options and production closed connection builder with no token/callback.
   Do not implement task011 or alter its frozen test bundle.
5. Rebuild full solution, run affected existing full SqlServer, R4.Web, API,
   Core, Azure suites and existing mocked categories with nonzero minima.
   Use explicit LOCALAPPDATA dotnet executable and PATH prefix for all direct
   commands; no warning/SDK/filter/assertion weakening. No installs/restores
   except actual missing dependency failures.
6. Mandatory modernization tool checks: build, CVE, consistency, completeness,
   unit test tool; record exact limitations. Tool build has returned86/86 PASS
   in137.07s but exposes no executable/command proof, so it cannot substitute
   for the strict explicit-executable command. Do not claim SDK provenance for
   opaque tool operations. Execute completeness recommended searches.
7. Non-destructive runtime inspection only. No Docker pipe found at review;
   SQL Server2025+/real site-CA TLS/schema execution remain UNVERIFIED under
   approved offline plan. No deployment/image/resource actions.
8. Record actual outputs, modified paths, timing and cumulative010 work in
   attempt/report/summary, task010 taskSummary, summary.json task010 and parent
   Execution Timeline. Preserve other task objects, especially009 timing
  4029.1653955s and attempt3 uncertainty. No goalStatus in tasks.json. Stop010.

## Version control and scope

Coordinator-supplied branch `users/degautam/azure-local-port`; no branch queries
or changes. Preserve unrelated/preexisting changes. No downstream execution.
Public FHIR/SMART behavior and Azure defaults unchanged; SQL native path does
not acquire Azure tokens. Site CA trust is supplied via SSL_CERT_FILE, never
TrustServerCertificate bypass. SQL2025+ remains required for checked-in vector
schema even with semantic search disabled. Platform owns separate least-
privilege login, schema rights, backups, HA, certificate installation/rotation.
