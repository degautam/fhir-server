# Task013 frozen TC-HOST mapping and pre-generation audit

Read AGENTS first, repository instructions, all six rulebooks, hosting runbook/skill,
verify-test-baseline (complete), frozen infra decision table and TC-HOST001–009.
All dependencies are mock. No real/testcontainer prerequisites or credentials.
35 frozen files retain task012 SHA256 tree85B8CEDF79BE206AD231B9DE9CD5E27F1693CD5107667F86814ED49B4E475E21.
TC-SQL formal011 corrections retained; no TC-HOST re-freeze required.
Strict complete solution build BEFORE executable authoring passed at
2026-12-11T15:16:55.4495296+05:30, SDK11.0.100,0warnings/errors.

All methods below live in AzureLocal/AzureLocalHostingPostMigrationIT.cs,
existing R4 integration project; exactly nine Facts. Config from frozen
configuration/host.overlays.json and referenced base files. Per-test process
environment scope/hosts/files/clock restored on disposal, no shared-resource cleanup.

|TC|Method|Entry point / trigger pseudocode|Fixtures loaded (testdata-relative)|Non-mock|Forbidden trigger?|
|---|---|---|---|---|---|
|TC-HOST-001|TcHost001_AnonymousProbes|EP6 `client.Send(health)` local+Azure|host.overlays; requests; hosting.expected; outbound-tripwire.hosts|none|No|
|TC-HOST-002|TcHost002_ForwardedOrigin|EP4 `server.SendAsync(context with remote IP/forwarded headers)`; three specified rows plus disabled-gate control|host.overlays; requests; kc/smart-configuration.expected|none|No|
|TC-HOST-003|TcHost003_DisabledFeatures|EP1 `productionBuilder.Build(); resolve configured services`|host.overlays; hosting.expected|none|No|
|TC-HOST-004|TcHost004_RestartAndAuthorization|EP1+2+3 `Start; metadata/read; Dispose; repeat` plus401/403 controls|host.overlays; requests; identity/discovery-behaviors; otlp-collector.responses; token-endpoint.responses; kc/http-responses.expected; outbound-tripwire.hosts; referenced patient/token seed|none|No|
|TC-HOST-005|TcHost005_RuntimeImage|EP12 `File.ReadAllText(Dockerfile)` last runtime stage|hosting.expected|none|No|
|TC-HOST-006|TcHost006_ProtectedTrees|EP12 read file SHA256/listings; compare task012 protected tree checksums and immutable001 snapshot bytes (equivalent content evidence, no terminal git)|hosting.expected|none|No|
|TC-HOST-007|TcHost007_PortableDefinition|EP12 read recorded deploy/azure-local/r4/app.bicep; assert semantics/producers|hosting.expected; host.overlays|none|No|
|TC-HOST-008|TcHost008_UnhealthyProbe|EP6 `client.Send(health)` local+Azure, clock+6min restored; real health check|host.overlays; requests; hosting.expected|none|No|
|TC-HOST-009|TcHost009_NoCloudOrSecrets|EP12 read definition, forbidden substring/secret-pattern checks|hosting.expected|none|No|

HTTP uses production Program/Startup/TestServer, real auth/authorization/health/
forwarding/config/DI, existing external SQL/store/background seams. Observe SQL
workers as substituted, not real background database operation. Real non-SQL
hosted services start/stop; instrument composed registered client construction and
HTTP/SQL/credential tripwires throughout startup/request/shutdown. Static Bicep
compilation is a separate task013 user-required offline check, not a change to
frozen TC007's text-only trigger. Actual image/cluster/disconnected restart UNVERIFIED.
Nested overlay reference support in the existing loader is a routine harness repair,
not new fixture or expected behavior. Read all referenced files, no baseline edits.

Pre013 non013 object hashes:
tasks EC1CE722F287D1EB4D4A91729A42D81EF7AA31D347B8B6BE9F79D7FFB69681CB;
summary427E0F975AB62EE6A6EC0E9104DB1ADB0C026212E48C59401B4CE5E3CF0B0AE9.
