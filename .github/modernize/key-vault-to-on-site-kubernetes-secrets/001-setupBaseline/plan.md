# Task Plan — 001-setupBaseline (R4 secrets-configuration baseline)

| Field | Value |
|---|---|
| Migration session ID | `f74a67a9-4ad0-4c32-bdc9-5ccee1227f61` |
| Plan created | 2026-12-10 12:02:42 (+05:30) |
| Task | `001-setupBaseline` (type `setupBaseline`) |
| Skill | `create-test-baseline` (adapted for .NET / xUnit v3 / MTP) |
| Language | dotnet (verified: `Microsoft.Health.Fhir.sln`, `*.csproj`, `*.cs`) |
| Branch | `modernize/dotnet-20261210062847` (provided by coordinator; not created/switched here) |
| Baseline revision | `187e20d70b4cf21bcf1c5612f4581f6e97edc635` |
| Parent plan | `../plan.md` (shared; not modified by this task) |
| Rulebook | `.github/modernize/rulebook/` (all six files read; takes precedence) |

## Scope

- Produce a **specification only** baseline (no executable test code, no production code change).
- Freeze: `test-cases.md`, `infra-decision-table.md`, `testdata/` (synthetic only).
- Live output location: `.github/modernize/key-vault-to-on-site-kubernetes-secrets/test-cases/`.
- Per-run report: `.github/modernize/key-vault-to-on-site-kubernetes-secrets/001-setupBaseline/` (`plan.md`, `progress.md`, `baseline-summary.md`).
- Metadata: update `.metadata/tasks.json` (status, taskSummary) and `.metadata/summary.json`.
- Out of scope: KB-driven code migration, dependency/config changes, infra, containers, emulators, Azure access, CVE remediation.

## Steps

1. **Snapshot (done first)**: copy `src`, root build inputs and relevant test fixtures to a temporary, read-only snapshot. Record the commit, tree IDs, staged/unstaged state and a SHA-256 manifest. Abort the task if this fails.
2. **Analysis on snapshot**: inventory secrets-configuration entry points (`Program.Main`/host builder, configuration-source ordering, `DictionaryExpansionConfigurationProvider`, Key Vault gate, consumers bound through options, startup validation, the R4 HTTP surface affected by host wiring, authN/authZ).
3. **Existing test inventory**: map existing unit/integration/E2E tests and conventions (xUnit v3, NSubstitute, traits, MTP).
4. **Build from snapshot**: `dotnet build` of the R4 Web host and relevant test projects in the snapshot (Release, warnings as errors). Record failures as pre-existing.
5. **Run existing affected tests from snapshot** (no external services). Record counts and results.
6. **Write spec**: `test-cases.md` (four buckets per entry point, `Category=SecretsConfiguration`), synthetic `testdata/` fixtures, `infra-decision-table.md` (mode `mock`; every external dependency mocked).
7. **Validate spec**: required-field checklist, coverage gate, banned phrasings, data-reference existence, no secret-like values.
8. **Freeze & copy**: copy only the bundle into the live repo; record SHA-256 of frozen files.
9. **Validation tools**: build (`appmod-dotnet-build-project`), CVE check (informational only, no remediation per scope), consistency/completeness validation (expected: no code delta), tests (`appmod-dotnet-run-test`).
10. **Summary & commit**: `baseline-summary.md`, `tasks.json`, `summary.json`; commit with `appmod-version-control`.

## VALIDATION & FIX STEPS
Execute the following validation stages in sequence:

⚠️ **IMPORTANT FLOW STRUCTURE**:
- **Stage 1 (Build and Fix / Syntax and Fix)**: Has its own iteration loop of up to 10 rounds. Continue until build succeeds OR maximum 10 rounds reached.
- **Stages 2-5 (CVE, Consistency, Test, Completeness)**: Execute each stage once in sequence after Stage 1 completes.
- After all stages complete, proceed to Final Summary.

### Stage 1: Build and Fix Loop (Up to 10 rounds)
- This stage runs with its own iteration counter
- For each build failure: analyze error, implement fix, commit changes, and re-run build
- Continue until build succeeds OR maximum 10 rounds reached
- After completion, proceed to Stage 2

### Stages 2-5: Sequential Validation
Execute each stage once in the following order:
- Stage 2: CVE Validation and Fix
- Stage 3: Consistency Validation and Fix
- Stage 4: Test Validation and Fix
- Stage 5: Completeness Validation and Fix

### Stage 6: Build Validation (Final Check)
- Perform a final build to ensure all fixes are correctly applied
- If build fails, try to fix issues up to 5 attempts

> Task-specific constraint: this baseline task makes **no source changes**. Build/test failures observed on the frozen snapshot are recorded as **pre-existing** and are not fixed here. CVE findings are recorded but not remediated, because the scope excludes CVE work.
