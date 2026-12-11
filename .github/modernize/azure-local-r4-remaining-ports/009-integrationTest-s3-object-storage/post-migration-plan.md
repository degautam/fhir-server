# Task 009 repair — frozen TC-S3 materialization

Attempt start: 2026-12-11T12:21:25.9414564+05:30.
Dependencies 001 and 008 are success. Frozen bundle is read-only.
Strict solution build passed at 2026-12-11T12:26:26.6692634+05:30:
SDK 11.0.100, Release, -warnaserror, zero warnings/errors.

All rows use S3ObjectStoragePostMigrationIT, one Fact per TC; production R4
Program/Startup, configuration, DI and storage implementations remain real.
Only external transports/stores are substituted. No non-mock dependencies.
Configuration comes from the frozen s3.overlays.json/baseFile; cleanup disposes
host, transports and restores environment. No live resources are modified.

| TC | Method | Entry / trigger pseudocode | Fixtures loaded | Forbidden trigger? |
|---|---|---|---|---|
| TC-S3-001 | TcS3001_AzureTwin | EP-1 Compose/resolve Azure services | overlays, azure base | No |
| TC-S3-002 | TcS3002_Export | EP-8 Connect/WriteFilePart/Commit | overlays, export-lines, seed, expectations | No |
| TC-S3-003 | TcS3003_Multipart | EP-8 Connect/write generator/CommitFile | seed generator | No |
| TC-S3-004 | TcS3004_ExportKey | EP-8 Connect/write/Commit | export-lines, expectations | No |
| TC-S3-005 | TcS3005_AccessDenied | EP-8 Connect/write/Commit | seed behavior, expectations | No |
| TC-S3-006 | TcS3006_Unreachable | EP-8 Connect or WriteFilePart | seed behavior, expectations | No |
| TC-S3-007 | TcS3007_Properties | EP-9 GetPropertiesAsync | seed, patients, expectations | No |
| TC-S3-008 | TcS3008_Download | EP-9 DownloadResource/read | patients, expectations | No |
| TC-S3-009 | TcS3009_Ranges | EP-9 DownloadResource/read offset and large | seed, patients, expectations | No |
| TC-S3-010 | TcS3010_Empty | EP-9 GetProperties/DownloadResource | expectations | No |
| TC-S3-011 | TcS3011_ImportKey | EP-9 GetProperties/DownloadResource | seed, patients | No |
| TC-S3-012 | TcS3012_MissingForeign | EP-9 GetProperties | seed, expectations | No |
| TC-S3-013 | TcS3013_Anonymization | EP-10 FetchAsync | config, seed, expectations | No |
| TC-S3-014 | TcS3014_ETag | EP-10 FetchAsync | seed behavior, expectations | No |
| TC-S3-015 | TcS3015_ConfigErrors | EP-10 FetchAsync | seed, expectations | No |
| TC-S3-016 | TcS3016_MissingSettings | EP-1 Compose | overlays, expectations | No |
| TC-S3-017 | TcS3017_Ambiguous | EP-1 Compose | overlays, expectations | No |
| TC-S3-018 | TcS3018_ErrorFile | EP-9 prepare/upload/commit/append/lease | frozen spec inline bytes, seed | No |

Azure twin operation is an additional assertion within TC-S3-001, not another
test. Import staging cleanup in TC-S3-018 exercises paging via substituted
transport. Generated identifiers fixed by the frozen spec are confined to
per-test in-memory stores, never shared services.
