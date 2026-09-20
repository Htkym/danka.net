# Archive foundation critical review revision 2

## Fixed target

- Repository: `D:/gitroot/danka.net`
- Supplied HEAD: `1402839`
- Snapshot: `artifacts/fleet-mvp/archive-foundation-review-input-2.json`
- Snapshot SHA-256: `177586C34E0B33213BC0BB09C6EF929D8A88153B2944ACD2D2623824CC3ACD80` (matched)
- All eleven listed files matched their pinned SHA-256 values before review.
- Revision 2 changes only the missing braces around the `DrainAsync` `try` body in `ProtectedArchive.cs`; the other ten hashes are unchanged.

## Finding

### Medium: an oversized ZIP entry table is materialized before the archive entry limit can reject it

- Location: `src/Danka.NET.Infrastructure/Protection/ProtectedArchive.cs:101-106,157-160,210-225,229-238`.
- Reproduction condition: supply a syntactically valid ZIP64 stream containing one `header.json` plus hundreds of thousands or millions of tiny extra central-directory entries. Call `ReadHeaderAsync`, or call `ReadAsync` with that stream.
- Expected: the explicit maximum of 200,000 chunks and rejection of extra ZIP entries should bound hostile archive parsing and return a controlled invalid-archive failure.
- Actual: `GetSingleEntry` enumerates `archive.Entries` while locating `header.json`. .NET's `ZipArchive` materializes the central-directory entry collection before this loop can finish. The implementation does not inspect or cap the central-directory count before that materialization. `ValidateArchiveEntries` checks `archive.Entries.Count` only after the header and authenticated manifest have already been read. A sufficiently large entry table can therefore consume excessive memory or terminate the process before the configured limit produces `InvalidDataException`.
- Impact: a user-selected malformed backup or portable archive can deny service during the unauthenticated header phase. This does not expose plaintext or bypass authentication, but it defeats the stated bounded-reader property.
- Existing defense: authenticated manifest file/chunk/length limits and exact missing/extra-entry checks are present, but they run too late for this case. `ProtectedArchiveTests.RejectsTamperingWrongKeyHeaderTruncationMissingAndExtraEntries` covers one extra entry, not an oversized central directory (`tests/Danka.NET.Infrastructure.Tests/Protection/ProtectedArchiveTests.cs:51-72,126-130`).
- Evidence status: static counterexample; not executed per assignment.

## Other inspected invariants

- The manifest is authenticated and exact expected ZIP names are checked before the consumer callback. Each chunk is authenticated before plaintext is returned, and an early-returning consumer is followed by a drain plus whole-file length/SHA-256 validation (`ProtectedArchive.cs:109-155,210-227,564-693`).
- Header, manifest, logical-name, file, chunk, and total-plaintext bounds match `docs/MVP-ARCHIVE-CONTRACT.md:5-11`. Empty files get one authenticated zero-length chunk. Logical names reject absolute paths, empty/dot segments, separators at the end, uppercase/non-ASCII characters, and duplicates (`ProtectedArchive.cs:309-411,513-555`).
- Failure clears the caller's seekable destination on a best-effort basis; plaintext chunk buffers, decrypted manifest data, encrypted work buffers, and keys derived from recovery codes are cleared (`ProtectedArchive.cs:43-98,124-154,430-555,632-689`; `src/Danka.NET.Infrastructure/Protection/KeyProtection.cs:88-117`).
- `WorkspaceSnapshot` uses SQLite backup into an encrypted database, reads metadata/assets/keyring from the frozen point, excludes the local DPAPI payload, verifies referenced immutable encrypted assets, deletes only its owned snapshot directory, and holds shared workspace keys rather than disposing them (`src/Danka.NET.Infrastructure/Storage/WorkspaceSnapshot.cs:11-93`). `LocalWorkspaceManager.UseWorkspaceAsync` holds an active-operation lease for the callback so the eventual archive caller must create, consume, and dispose the snapshot inside that callback (`src/Danka.NET.Infrastructure/Storage/LocalWorkspaceManager.cs:106-113,136-176`).
- `OutputFileStore.StageStreamAsync` keeps a read/write/delete-capable owned handle, supports readback before promotion, never overwrites a final path, and marks an unsuccessful temporary file for deletion (`src/Danka.NET.Infrastructure/Storage/OutputFileStore.cs:11-42,52-99`).
- Portable key wrapping uses an independent 256-bit archive key and binds its authenticated context to both `DatasetId` and `ArchiveId`; a different archive identity cannot unwrap it (`KeyProtection.cs:88-117`).

## Existing verification inspected

- `artifacts/fleet-mvp/snapshot-stream-test-3.log`: reported 1 test passed, 0 warnings.
- The pinned tests cover multi-chunk and empty-file round trips, early consumer return with drain, tampering/wrong key/header/truncation/missing/extra rejection, cancellation clearing a memory destination, encrypted snapshot isolation and deletion, portable context mismatch, streaming readback, no overwrite, and temporary-file cleanup.

## Limitations

- Per assignment, no build, test, restore, native run, or Git command was executed. Root's revision-2 archive test run was still pending during this review.
- Backup/export orchestration, import allowlists, scheduling, final permission checks, and UI are not implemented in this fixed foundation and were explicitly excluded as missing-feature findings.
- Cleanup of a destination stream whose `SetLength(0)` itself fails remains best effort; the future file staging owner must dispose/delete rejected output as designed.

The finding and all affected paths require review again after a fix.
