# visitor-guide-review revision 2

## Fixed scope

- Snapshot SHA-256: `DC7811EF67FC6A0D189A1AA7493788B7B1C6E7B55B8F613A63A22762C88B8DE2`
- Snapshot HEAD: `c67c7fd64297cd27649a486082769047d5f61718`
- All 12 target files matched their recorded SHA-256 before review.
- Test log SHA-256: `9DED27279E1C45DF0476F1B22CC0CB02FA244D04C9F6B407901DD1895D5792B3`; supplied result reports 7 tests passed with 0 warnings.
- Review was limited to the revision 1 temporary-file cleanup finding, the native handle flags and lifetime, and direct finalization regressions.

## Result

The revision 1 Medium finding is resolved. No confirmed High or Medium regression was found in the bounded revision 2 scope.

## Resolution evidence

- Location: `src/Danka.NET.Infrastructure/Storage/OutputFileStore.cs:21-36,47-93`
- `CreateFileW` uses `CREATE_NEW`, `GENERIC_WRITE | DELETE`, `FILE_SHARE_READ | FILE_SHARE_DELETE`, `FILE_FLAG_OVERLAPPED | FILE_FLAG_WRITE_THROUGH`, and a normal file attribute. The native handle is wrapped in the returned `FileStream` and remains open from creation through final promotion or failed-output disposal.
- Because the owned handle requests write and delete access, any later opener must share both write and delete. A reader that omits delete sharing, including the revision 1 counterexample, is denied while the staging handle is alive. The owned handle itself shares read and delete, allowing a cooperating reader and the final rename.
- Failed staging and failed finalization call `SetFileInformationByHandle` with `FileDispositionInfo` and a one-byte true `BOOLEAN` through the still-owned handle, then close that handle in `finally`. An allowed reader already shares deletion, so it cannot prevent the disposition; removal completes when the last such handle closes.
- Successful finalization revalidates the directory, rejects a reparse-point temporary entry, and performs the existing same-folder `File.Move(..., overwrite: false)` while the staging handle remains open. It sets `finished` only after the move succeeds, then closes without setting deletion disposition. Existing destinations remain protected by both the explicit check and the non-overwriting move.
- `DisposeAsync` is idempotent after the stream handle closes. If rename throws, `finished` remains false and the normal `await using` unwind marks the owned temporary for deletion.

## Regression checks

- The staged bytes are still written asynchronously, checked for cancellation, flushed with `flushToDisk: true`, and kept under an unguessable `CreateNew` name beside the selected destination.
- The handle is not closed between staging and the final database/permission/session snapshot, so the delete-sharing guarantee covers the entire vulnerable interval identified in revision 1.
- The Windows-only P/Invoke boundary matches the application's Windows-only platform. `FILE_FLAG_DELETE_ON_CLOSE` is not used, so successful promotion does not depend on clearing an irrevocable flag.
- The six previous visitor-guide cases and the new native-sharing cleanup case are included in the supplied seven-test result. The new test verifies denial of a reader without delete sharing and eventual removal while an allowed reader remains open through disposal.

## Limitations

- Per instruction, no build, test, restore, native launch, Git operation, or source modification was performed during this review.
- The supplied test log, source flags, and Windows handle lifetime were inspected. Process termination, machine failure, filter-driver faults, and speculative cleanup frameworks are outside this review scope.

