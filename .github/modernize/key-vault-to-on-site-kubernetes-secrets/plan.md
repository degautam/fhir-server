# Modernization Plan: On-site secrets for the R4 FHIR host

**Project**: Microsoft FHIR Server
**Language**: `dotnet`
**Status**: Planning complete; awaiting top-level Execute/Review approval.
**Execution**: Not started. Assessment intentionally skipped.

## Technical Framework

- C# / ASP.NET Core; checked-in target framework `net11.0`.
- SDK pinned by `global.json` to `11.0.100`; no SDK or framework upgrade.
- MSBuild solution `Microsoft.Health.Fhir.sln`, centrally managed NuGet packages.
- Azure SQL/SQL Server and Cosmos DB backends remain unchanged.
- Existing secrets integration uses Azure Key Vault configuration and Azure.Identity.
- Tests use xUnit v3, NSubstitute and Microsoft.Testing.Platform.

## Overview

Enable the R4 web host to consume secrets created on site and delivered as
environment variables from Kubernetes Secrets, while retaining the existing
Azure Key Vault behavior. Follow the repository's existing configuration
abstractions, preserve FHIR behavior and authorization, and prove the changed
configuration boundary using mocked external dependencies.

This is the first dependency port, not a complete Azure Local deployment.
No application code, tests, baseline capture, builds or migration commands have
been executed while preparing this plan.

## Migration Impact Summary

| Application | Original service | Local alternative | Selection |
|---|---|---|---|
| R4 host | Azure Key Vault | On-site Kubernetes Secrets | Configuration |

Azure retains its Key Vault authentication and configuration behavior.
Local secret consumption requires no Azure credential or Kubernetes API client.

## Constraints and Context

### Loaded instructions and rulebook

- Root `AGENTS.md`, `CLAUDE.md`, `.github/copilot-instructions.md`, and
  `.github/instructions/fhir-security.instructions.md`.
- All six rulebook files: `charter.md`, `config-contract.md`, `platform.md`,
  `scope.md`, `targets.md`, and `validation.md`.
- The secrets-port checklist in `.github/modernize/azure-local-runbook.md`.
- Project skill `azure-key-vault-to-secret-store-extension`, location `project`,
  specifically its **generated on site** variant.
- No `.github/modernize/.memory/bias-patches.yaml` was present; no active patch
  constraints or patch conflicts were found.

### Binding scope

- Configure and test Azure Local only for
  `src/Microsoft.Health.Fhir.R4.Web/Microsoft.Health.Fhir.R4.Web.csproj`
  and the shared dependencies needed for this secrets port.
- Shared changes must still compile for R4B, R5 and STU3. Do not configure or
  claim Azure Local verification for those hosts.
- Preserve Azure implementations, packages, committed configuration defaults,
  configuration-source ordering and override semantics. Use one application
  codebase/image for both targets; creating an image is outside this plan.
- Keep public FHIR/SMART behavior and resource-level authorization unchanged.
  Follow interface-based DI, public XML documentation and repository conventions.
- Only migrate the Key Vault secrets dependency. Do not add independent telemetry,
  identity, SQL, Blob or hosting migrations.
- User scope explicitly excludes assessment, infrastructure provisioning,
  deployment, containerization, security/CVE tasks, unrelated refactoring,
  dependency remediation and SDK/framework upgrades. No such task is generated.
- Never add credentials or secret values to code, committed settings, test
  artifacts, logs or errors. Use synthetic test data only.
- Do not add a cloud fallback, Azure SDK client or managed-identity credential
  to the local **secrets** branch. No application Kubernetes API access is needed.
- Do not weaken TLS or authentication. Existing Azure paths elsewhere remain
  outside this port; do not describe the whole host as disconnected-ready.

## Current Evidence and Intended Contract

`src/Microsoft.Health.Fhir.Shared.Web/Program.cs` currently builds configuration,
adds dictionary expansion for environment values, and calls `AddAzureKeyVault`
with a system-assigned `ManagedIdentityCredential` only when
`KeyVault:Endpoint` is not empty. Shared `appsettings.json` already defaults
`KeyVault:Endpoint` to null. The R4 project imports this shared program and
references the Key Vault configuration and identity packages.

No direct application `SecretClient` read was found in the inspected `src`
matches. Do not invent one to replace. Key Vault key-related Cosmos diagnostics
are not application secret reads and are not this migration's scope.

The migration must retain useful existing behavior rather than replace an
already-working endpoint gate unnecessarily. Establish a testable configuration
boundary with only the changes needed to satisfy these contracts:

- **Azure**: a configured vault endpoint keeps the current Key Vault provider,
  credential behavior, secret-name mapping and precedence relative to existing
  JSON, environment, command-line and development-auth configuration sources.
- **Azure Local**: leave `KeyVault:Endpoint` unset. Resolve the same application
  setting names from environment variables supplied by on-site Kubernetes
  Secrets. No Key Vault provider/client or credential is constructed or called
  in this branch, even when a required value is missing.
- Preserve Key Vault `Section--Key` to configuration `Section:Key` equivalence;
  the local environment name is `Section__Key`. Keep dictionary expansion.
- Required secret-backed settings for enabled, in-scope consumers fail at
  startup with setting names only, never values. Do not require secrets for
  disabled features or make optional existing Azure/development settings
  mandatory. Do not introduce a blanket required-secret list.
- Malformed provider configuration fails clearly rather than silently selecting
  a different provider or making an unintended Azure request.
- Use environment delivery for this port. Environment values are read on process
  start; after platform rotation, restart the workload to consume the new value.
  No hot-reload guarantee or mounted-file watcher is introduced.

The execution-time inventory records setting names, consumers, whether required
for an enabled feature, previous Key Vault name where known, local environment
name, and rotation/restart behavior. The application cannot enumerate a deployed
vault's secret inventory from source; do not contact a real vault to fill gaps.
Candidate configuration consumers include SQL and enabled export/import settings,
but this port does not implement their later local providers or credentials.

## Platform Handoff — Documentation Only

The platform team creates and rotates secrets **on site**, using its own setup
and rotation scripts, and exposes the mapped environment names through the Recipe
Pack's `containerEnvFromSecrets`. Do not implement those scripts in this port.
Application documentation must list required names, not values or resource IDs.
After a value changes, the platform restarts the workload; restarting without
Azure connectivity must not cause a Key Vault call in the secrets branch.

No Secret Store extension, CSI driver, `SecretProviderClass`, `SecretSync`,
Key Vault synchronization, Kubernetes Secret manifest, cluster, Radius
definition, Dockerfile or infrastructure template is created by this plan.
The installed skill's name does not imply installing its optional extension.

Other rulebook prerequisites remain later-port/platform work: SQL selection
instead of Cosmos; disabled ACR-dependent conversion and artifact retrieval;
disabled Azure embeddings; no local Log Analytics/Network Security Perimeter
provisioning; site CA, registry, ingress and network controls. Document these
without changing Azure defaults or adding tasks for them here.

Key Vault signing/encryption/wrapping operations, if discovered in the affected
secret-consumer inventory, are recorded as unsupported offline gaps, not silently
converted to secret values.

## Execution and Verification Approach

The machine-readable task breakdown is in `.metadata/tasks.json`.
It contains exactly three first-class tasks: baseline capture, one dependency
transformation and post-migration integration verification.

The baseline task snapshots `src` before live source mutation and freezes the
source identity, test cases, synthetic test data and infra-decision table.
Capture root build inputs, relevant test fixtures and existing staged/unstaged
state with that source identity. The baseline uses only the frozen snapshot.
Snapshot materialization must finish before any live edit; after that, baseline
analysis and the transformation can proceed independently. Both tasks have
empty dependency lists. Integration verification depends on both.

Build the relevant source successfully before writing executable tests, as
required by `AGENTS.md`. Baseline specification capture is not test-code writing.
Record pre-existing build failures separately; never delete or skip tests to
obtain a pass. Reuse the frozen infra-decision table without switching to real
services or broadening scope.

Keep actual configuration composition, binding, validation and host wiring
under test. Mock only external boundaries with NSubstitute or the repository's
established test substitutes. Do not merely test a reimplementation of the
endpoint condition in test code.

Mock all external dependencies reached by the focused tests, including vault
transport/credential boundaries, SQL/Cosmos, storage, identity discovery and
telemetry where relevant. No cluster, cloud login, real credential, container,
emulator, Azurite, database or outbound service is required. New fixtures must
not reuse the existing E2E fixture unchanged: it starts external dependencies.
Keep mocked tests independently selectable from service-backed integration suites.

### Required test coverage

- Unset and empty local vault endpoint: environment-to-configuration-to-consumer
  binding succeeds, including `__` nesting and existing dictionary expansion.
- Local secret startup: zero Key Vault provider/client and credential construction,
  zero outbound Azure requests, with tripwires at those boundaries.
- Missing required enabled-consumer setting: deterministic startup failure naming
  the setting, no secret disclosure, and no cloud fallback.
- Disabled consumers: no new secret requirement or external initialization.
- Azure endpoint configured: exercise production registration with substituted
  external boundaries and synthetic secret responses. Preserve source ordering,
  Key Vault name mapping, credential selection and existing defaults.
- Invalid configuration, restart with a changed environment value, process-level
  environment isolation and restoration, and Azure/local branch isolation.
- Add an in-process R4 HTTP smoke/regression test for the affected host wiring,
  with dependency protocols mocked and authentication/authorization still active.
  Assert the unchanged success/denial contract; do not substitute the auth handlers
  or use a production development-identity workaround.

R4 unit coverage belongs in the R4 Web unit-test project (and shared Web tests
only where it genuinely applies across hosts). The existing R4 integration
project already uses TestHost; add only the project references/package
declarations needed for focused R4 host tests, following central package
management and explicit shared `.projitems` inclusion conventions.

### Planned commands and evidence

Run from the repository root, using the checked-in SDK and MTP conventions:

```powershell
dotnet build Microsoft.Health.Fhir.sln --configuration Release -warnaserror
dotnet test --project src/Microsoft.Health.Fhir.R4.Web.UnitTests/Microsoft.Health.Fhir.R4.Web.UnitTests.csproj --configuration Release --no-build -- --report-trx
dotnet test --project test/Microsoft.Health.Fhir.R4.Tests.Integration/Microsoft.Health.Fhir.R4.Tests.Integration.csproj --configuration Release --no-build -- --filter-trait "Category=SecretsConfiguration" --report-trx
```

Give new mocked integration cases the `Category=SecretsConfiguration` trait;
verify MTP's selected-test count is nonzero and report it. Run the existing
affected-project unit tests, including shared Web/API configuration tests, and
record every command and result. If new shared test code is added, run its tests
in all importing hosts; this does not add local host configuration to their scope.
Confirm shared-source compilation through the full solution build.

Also trace the selected local secrets branch for Azure namespaces/host names,
and examine diffs for unintended credentials and changed Azure defaults. These
are migration acceptance checks, not a separate security/CVE task. Namespace
presence in the retained Azure implementation is not itself a failure.

Report source, build, unit and mocked integration results separately.
Mark live Azure Key Vault behavior, Kubernetes delivery/rotation, site-CA/wire
compatibility, actual disconnected workload restart and other dependency ports
as **unverified**, not passed. No real-service container is named as this
secrets port's target, so none is provisioned or run.

## Planning Validation and Approval

Plan scope matches the supplied request and secrets-port runbook. No unanswered
scope choice requires input. Approval belongs to the top-level Execute/Review
flow; this plan grants no execution approval.

See `rulebook-compliance.md` for rule traceability and tooling limitations.
The installed tasks schema uses incompatible closed `allOf` branches: strict
validation rejects task fields declared by the other branch. Validate JSON,
effective per-task field/type constraints and DAG independently, report this
schema defect, and do not modify the installed schema or claim strict schema
validation passed. No migration/test result is implied by planning validation.

Markdown preview was skipped because no preview tool is available.
