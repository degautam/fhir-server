# Rulebook Compliance — Planning

**Scope**: R4 secrets dependency only. Execution has not started.

## Validation status

Automated `validate-rulebook-compliance` was skipped: that skill is not in the
available skill registry. The following is direct planning traceability, not an
automated compliance certificate or runtime verification.

| Source | Planning coverage |
|---|---|
| `charter.md` | One dependency; public behavior retained; no local cloud fallback. |
| `config-contract.md` | Existing setting names, `__` environment mapping, startup validation, Azure defaults retained. |
| `platform.md` | Platform services remain prerequisites, not application tasks. |
| `scope.md` | R4-only local support; other hosts compile; remaining ports deferred. |
| `targets.md` | On-site Kubernetes Secrets; exact project skill; no extension/sync. |
| `validation.md` | Build, existing/new tests, no local secrets Azure calls, no secret disclosure, Azure regression coverage. |
| Secrets runbook | Exactly setupBaseline, transform and integrationTest; no other task types. |
| Current user scope | No assessment, infrastructure, deployment, containerization or security/CVE task. |

No bias-patches file was present. No patch constraints were applied.

## Task schema limitation

The installed authoritative `tasks-schema.json` closes both `taskBase` and each
type-specific object using `additionalProperties: false` inside `allOf`.
For example `snapshotFolder` is forbidden by `taskBase`, while `id`,
`description`, `requirements` and `dependencies` are forbidden by the
setupBaseline-specific branch. Thus these otherwise documented task shapes
cannot pass strict Draft 2020-12 validation of that installed schema.

Do not silently edit the plugin schema or pretend strict validation passed.
Planning validation checks JSON parsing, the union of documented base and
type-specific fields, required fields and values, unique IDs, acyclic known
dependencies, exact project skill, snapshot path, language and requested scope.
Report this compatibility warning to execution tooling.

Observed planning checks:

- JSON parsing and effective documented field/type constraints: **passed**.
- Exactly three requested task types and `metadata.language=dotnet`: **passed**.
- Unique IDs, known dependencies and acyclic convergence DAG: **passed**.
- Project skill name/location and source snapshot path existence: **passed**.
- Required plan artifacts exist; no task claims execution results: **passed**.
- Strict installed-schema constraints: **failed**, defect reproduced for all
  three tasks; effective validation merged base/type fields in memory only.
- `git diff --check`: **passed** for tracked changes. Generated artifacts were
  also checked directly for trailing whitespace and valid text/JSON.

## Verification limits and approval

All builds, tests and baseline execution are **not run** at planning time.
Mocked integration tests are planned, not proof of actual Kubernetes secret
injection, platform rotation, live Azure authentication or disconnected operation.
Those real-platform checks remain explicitly unverified.

No real-service container is this port's target. The user explicitly requested
mocked dependencies, so no additional live-service test task is introduced.
The general no-Azure rule is enforced at the local secrets boundary in this
increment; full-host disconnected readiness requires later dependency ports.

Top-level Execute/Review approval is required before execution.
Markdown preview skipped: no preview tool is available.
