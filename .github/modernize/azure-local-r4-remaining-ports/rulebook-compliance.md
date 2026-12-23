# Rulebook Compliance — Planning

**Scope**: R4 host, ports 2–7 (telemetry, sign-in, managed identity, Blob, SQL, hosting).
Execution hasn't started.

## Validation status

The automated `validate-rulebook-compliance` skill isn't in the available skill registry, so it
was skipped. The table below traces each rule source to the plan by hand. It isn't an automated
compliance certificate.

| Source | How the plan covers it |
|---|---|
| `charter.md` | Azure Local paths use no Azure PaaS, SDK, Entra ID or managed identity, and don't fall back to Azure. Nothing is hard-coded, and certificate validation stays on (site CA via `SSL_CERT_FILE`). **Deviation:** six ports in one plan, by explicit user request; they run one at a time. |
| `config-contract.md` | Uses the contract's variable names (`Telemetry__Exporter`, `OTEL_EXPORTER_OTLP_ENDPOINT`, `IDENTITY_*`, `CONNECTION_*`, `containerEnvFromSecrets`). The provider is chosen at startup, missing values fail startup with a clear message, and Azure defaults stay committed. |
| `platform.md` | Ingress, certificates, registry, alerting and networks are platform prerequisites, not tasks. |
| `scope.md` | R4 only; other hosts must still compile. Mode is Azure and Azure Local. The turned-off settings are applied in task 012, and no task ports the five turned-off services. **Deviation:** port order changed by the user (MI → Blob → SQL instead of SQL → MI → Blob); tasks 006, 008 and 010 coordinate. |
| `targets.md` | Each transform names exactly the project skill that `targets.md` assigns, with location `project`. The per-dependency rules are copied into the task requirements. |
| `validation.md` | Every task requires a build, existing tests, new tests, no Azure on the local path, no secrets, and an Azure-path regression. Item 4 (real containers) is **unverified** because the user asked for mocks. |
| Runbook ports 2–7 | Each port's checklist items appear in its task requirements. Exceptions: "choose commit" is replaced by no commit (user requirement), and the agent doesn't create a branch. |
| User request | 6 transforms, each followed by its own integrationTest task, plus one setupBaseline. No infrastructure, deployment, containerization or security/CVE task. No commit or push. Timestamps are recorded per task. |

No bias-patches file was found, so no patch constraints were applied.

## Planning checks

- `tasks.json` is valid JSON. IDs are unique. Every dependency names an existing task, and the
  dependency graph has no cycles. Transforms run one at a time. **Passed.**
- The 6 project skills exist under `.github/skills/<name>/SKILL.md`. **Passed.**
- `metadata.language=dotnet` and `snapshotFolder=src` (the folder exists). **Passed.**
- Strict validation against the installed schema: **known schema defect**, the same as in the
  Key Vault plan. The closed `allOf` branches reject each other's fields, so strict validation
  can't pass. The installed schema wasn't changed.
- Integration-test IDs add a port suffix to `{seq}-integrationTest` so that each port has a
  unique ID. The type is still `integrationTest`.

## Verification limits

No builds, tests or baseline capture ran during planning. Mocked tests can't prove wire
compatibility or authentication against a live Collector, Keycloak, SeaweedFS or SQL Server,
Kubernetes secret delivery, `rad deploy`, or a restart with the link to Azure cut. Those checks
stay **unverified**.
