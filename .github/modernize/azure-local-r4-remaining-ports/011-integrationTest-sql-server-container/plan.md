# Task011 execution plan — authorized attempt 2

## Attempt 2 amendment (2026-12-11)

User explicitly authorizes formal correction/re-freeze of TC-SQL001. Preserve
the original input and exact enum8, not enum7; archive before/after and validate
the freeze checklist. This supersedes the historical readiness handoff below,
without regenerating the parent plan or rerunning001–010.
Actual attempt2 start: 2026-12-11T14:34:37.7677775+05:30 (persisted first).
Strict pre-authoring solution build PASS: 0 warnings, 0 errors, 17.54 seconds.
Follow steps3–6 below, adding missing-user/server substeps required by metadata
to TC-SQL004 using the existing local-parts fixture with a single unset.
No new baseline cases, production normalization, dependencies or SDK changes.

Session: `29ccb05f-73a0-4d56-94fd-3b70fe8cb34e`; language: dotnet.
Workspace: `C:\workspaceprnew\fhir-server`.
Actual attempt1 start: `2026-12-11T14:18:53.4648180+05:30`, persisted first.
Coordinator supplied branch: `users/degautam/azure-local-port`.

The parent plan and task011 requirements remain authoritative. Only011 is
authorized. Prerequisites001 and010 are persisted success; no rerun/status
change to001–010. Historical blocked-without-attempt text is not current.

## Inputs loaded

AGENTS.md, CLAUDE.md, .github/copilot-instructions.md,
.github/instructions/fhir-security.instructions.md; all six rulebook files;
SQL checklist in azure-local-runbook.md; parent plan, tasks and summary;
frozen TC-SQL001–010, infra decision table, SQL overlays/expectations and Azure
base; task010 persisted verification/timing; project SQL migration skill;
installed verify-test-baseline skill and create-test-baseline readiness checklist.
The installed modernization-integration-tests skill is Java-only, not applicable.

## Ordered scope and gates

1. Verify protected fingerprints and frozen spec readiness. Never edit frozen
   files. Any spec inconsistency requires coordinator-owned re-freeze handoff
   before executable test generation (verify-test-baseline steps3/8).
2. If readiness passes, build strict complete Release solution before authoring
   executable tests. Every build/test must use the exact LOCALAPPDATA executable,
   prefixing its directory to process PATH. SDK11.0.100; --no-restore; no SDK/
   warning/guard/filter bypass.
3. Generate exactly10 methods, one per frozen TC-SQL, in existing R4 integration
   project, category SqlServerContainer. Use production Program/Startup/TestServer,
   real security handlers and production DefaultSqlConnectionBuilder; never open
   SQL. Existing R4HostComposer currently substitutes ISqlConnectionBuilder, so
   it needs an opt-in preservation seam before these SQL cases can use it.
   Keep defaults for prior categories unchanged. Only external store/transport/
   hosted-service boundaries may be mocked.
4. Assert every frozen positive/negative, including native environment password,
   TLS mandatory/no trust bypass, no token/callback/Entra/Azure credentials or
   Cosmos, safe missing settings, unchanged Azure connection and schema options.
   SQL Server2025/schema/site-CA wire TLS remain UNVERIFIED, not mocked prerequisites.
5. Rebuild; run full affected SQL/Web/API/Core/Azure units, category with nonzero
   minimum10 and prior mocked97 regression; inspect actual runner/TRX counts.
   Required build/CVE/consistency/completeness/test checks remain gates, not waivers.
6. Update only011 metadata/summary and append timeline/report with actual wall
   clock timing. No deployments, resource changes or012–013 execution.

## Readiness disposition

**BLOCKED / NEEDS_INPUT before step2.** Frozen TC-SQL001 requires Azure input
Authentication=ActiveDirectoryMSI unchanged AND enum equality with
ActiveDirectoryManagedIdentity. Installed driver enums are8 and7 respectively.
The frozen expectation's assertion that they are equal is false. Cannot
normalize the expected value to actual input as task010's separate unit test
does: that would silently weaken this frozen integration assertion.

No dependency/configuration/code/test/package changes planned while handoff
is pending. No new baseline or silently rewritten expectation. Coordinator must
authorize and perform the explicit unfreeze/amend/re-validate/re-freeze cycle,
or provide a consistent frozen acceptance contract. No credentials needed.
See verification-summary.md for fresh probe output and limits.
