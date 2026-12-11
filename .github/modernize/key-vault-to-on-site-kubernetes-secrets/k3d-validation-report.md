# Azure Local secrets port: k3d validation

Run: 2026-12-10 15:48 +05:30 | Cluster: k3d-fhir-azure-local | Image: fhir-r4:azure-local-test | Commit: 1b4640950

| Id | Check | Result | Detail |
|---|---|---|---|
| T1 | Starts healthy from the Kubernetes Secret | PASS | ready=True health=200 metadata=200 |
| T2 | Creates and reads a Patient | PASS | create=201 read=200 id=bae37503-00a4-4317-9d75-9beca6285f12 |
| T3 | Uses the changed Secret after a restart | PASS | ready=True sessions: rotated=4 initial=0 |
| T4 | Missing secret fails startup, naming the setting only | PASS | crashed=True namesSetting=True leaksValue=False |
| T5 | Restarts and serves requests with egress cut | PASS | beforeCutReachedAzure=True afterCutReachedAzure=False ready=True health=200 read=200 |
| T6 | Control: KeyVault__Endpoint set fails without Azure | PASS | crashed=True keyVaultError=True |

Passed 6 of 6.

Not covered: security, telemetry, export and import, $convert-data and vector search are off until their ports are done. SQL Server uses TrustServerCertificate=True because the local cluster has no site CA.
