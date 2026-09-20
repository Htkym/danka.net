# Schema upgrade critical review

Status: completed review, no confirmed High or Medium findings.

## Fixed target

- Task: `schema-upgrade-review`, revision `rev1`
- Main revision: `d5b0bf6f80fe9acb8c6b7261b0400d1d1d41f0ba`
- Snapshot: `artifacts/fleet-mvp/schema-upgrade-snapshot.json`
- Snapshot SHA-256: `61E2D71189C04D3359E0E7D044BFDA42FACAC4F591AB7C67440512015B4B6D6E`
- All 15 file hashes listed by the snapshot matched at review start.

## Findings

No confirmed High or Medium findings.

The reviewed flow preserves the required ordering and defenses:

- `WorkspaceBootstrap.Upgrade.cs:24-34` reads and validates the selected schema 1 generation, then authenticates against that original encrypted database. `SqliteAuthenticationGateway.cs:36-75` records a bad password and commits the failure count and lockout state in the original database before returning failure. `WorkspaceBootstrap.Upgrade.cs:32-33` also requires an active administrator role.
- `WorkspaceBootstrap.Upgrade.cs:35-70` creates a separate staging generation, uses SQLite backup for the encrypted database, copies asset bytes and compares source/copy SHA-256, copies the wrapped keyring, upgrades only the copied database, adds an upgrade audit record, decrypts every descriptor-backed asset, and validates the resulting database before writing the schema 2 manifest.
- `DatasetSchemaUpgrade.cs:12-26` requires an exact schema 1 definition before DDL. The two table rebuilds run in one immediate transaction while foreign-key enforcement is temporarily disabled. Disposal rolls back an incomplete rebuild, and the `finally` restores foreign-key enforcement.
- `MapSchema.cs:36-43` changes schema 2 verification evidence from the composite `MapShape` foreign key to `SourceRevisionId -> MapRevision.Id`; `ShapeId` remains stored as historical data. The independent revision, map document, burial space, and checking-user foreign keys remain.
- `WorkspaceBootstrap.cs:134-149` and `WorkspaceBootstrap.Upgrade.cs:60-69` require exact schema equality, `PRAGMA integrity_check`, `PRAGMA foreign_key_check`, required settings/admin rows, and successful decryption/hash validation of every referenced asset before publication.
- `WorkspaceBootstrap.Upgrade.cs:71-84` observes cancellation before promotion, moves the fully prepared generation to its final name, writes and flushes a unique pending pointer, observes cancellation again, and atomically replaces `workspace.json` while retaining a backup pointer. The old generation is never deleted.
- `WorkspaceBootstrap.Upgrade.cs:93-132` deletes only the invocation-owned pending pointer and generation when publication has not completed, after checking that the generation is directly under the expected `generations` directory and is not a reparse point.
- `LocalWorkspaceManager.cs:67-78` reserves the manager opening state for the whole operation and disposes a returned candidate on any failure before attachment. The workspace file lock in `WorkspaceBootstrap.Upgrade.cs:17-18` prevents a second cooperating open or upgrade.

## Evidence and checks

- Read-only `git rev-parse HEAD`: exit 0, matched the fixed main revision.
- Read-only `git status --short`: exit 0, showed the expected shared uncommitted work; no source, test, configuration, or Git state was changed by this reviewer.
- `Get-FileHash` for the snapshot: exit 0, matched the assigned SHA-256.
- Per-file SHA-256 comparison for all snapshot entries: corrected command exit 0, all 15 matched. The first formatting attempt had a PowerShell empty-pipeline parser error and exited 1; it did not execute mutations and was retried once with the parser issue corrected.
- Read-only source, caller, contract, diff, and test-log inspection commands: exit 0.
- Supplied `artifacts/fleet-mvp/workspace-upgrade-test-3.log` reports 2 tests passed and 0 warnings. This reviewer did not execute tests.

## Limitations and remaining acceptance work

- Failure injection and cancellation were reviewed from control flow only. Per assignment, no build, test, restore, application launch, or new reproduction was run. Mid-copy cancellation, SQLite backup/DDL interruption, disk-full behavior, pointer replacement failure, and process termination remain unverified by this review unless covered by evidence outside the assigned snapshot.
- The supplied two-test log covers successful preservation and draft-shape deletion, a bad credential count, and rejection of an unexpected asset. It does not itself demonstrate every I/O failure or cancellation boundary listed above.
- UI changes were being implemented separately and were not accepted here. Root remains responsible for integration, rerunning appropriate verification after any source change, and final acceptance.

## Changed paths

- `artifacts/fleet-mvp/schema-upgrade-review/review.md`
