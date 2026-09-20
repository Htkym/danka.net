# Memorial CSV critical review revision 2

## Fixed target

- Repository: `D:/gitroot/danka.net`
- Supplied HEAD: `1402839`
- Snapshot: `artifacts/fleet-mvp/memorial-csv-review-input-2.json`
- Snapshot SHA-256: `BC17066AD1A3EB99A62FA3A4AEEEBFB818CB0BBCC4D147E6B53513A59F9DA754` (matched)
- All seven listed files matched their pinned SHA-256 values before review.
- Revision 2 differs from revision 1 only in the test BOM assertion. The six product-file hashes are unchanged.

## Result

No confirmed High or Medium findings in the bounded scope.

## Evidence

- `MemorialCsvService.ExportAsync` captures an `ExportMemorialCsv` lease before work, links caller and session cancellation, checks the current actor and the displayed `ExpectedContentSequence`, and calculates directly from the exact rule plus `ReadInputsAsync` rather than a UI result subset (`src/Danka.NET.Application/Export/MemorialCsvService.cs:25-49`).
- `SqliteMemorialRepository.ReadInputsAsync` reads every non-deleted deceased record and all live household links without the UI 100-row limit (`src/Danka.NET.Infrastructure/Storage/SqliteMemorialRepository.cs:16-27`). `MemorialCalculator` uses the requested target year and confirmed rule, keeps all candidates and unresolved records, and preserves rule-item ordering (`src/Danka.NET.Domain/Memorial/MemorialCalculator.cs:9-61`).
- Candidate and unresolved rows include the rule ID/version, input content sequence, record ID, safe display fields, stable GUID-sorted household IDs/labels, calculation values, and review reasons (`src/Danka.NET.Application/Export/MemorialCsvService.cs:80-114`). This matches the initial CSV columns and stable multi-household requirement in `concept/v0.1/DankaNET_v0.1_Data_Design.md:520-526`.
- `SafeCsvWriter` emits a UTF-8 BOM, quotes every field, doubles quotes, preserves commas and line breaks, rejects invalid UTF-16, and prefixes values whose first significant rune is `=`, `+`, `-`, or `@` or whose first character is a control character (`src/Danka.NET.Application/Export/SafeCsvWriter.cs:9-58`). JSON-array fields cannot expose a contained label as a leading spreadsheet formula.
- After staging, export opens a final transaction and rechecks the content sequence, confirmed rule/version, latest database actor, original session lease, permission, and cancellation immediately before `Complete` (`src/Danka.NET.Application/Export/MemorialCsvService.cs:56-67`; `src/Danka.NET.Application/Security/AuthenticationSession.cs:84-103`).
- `OutputFileStore` stages beside the destination, holds delete access for cleanup, rejects an existing destination, and promotes with `File.Move(..., overwrite: false)`. Disposal marks an unfinished temporary file for deletion (`src/Danka.NET.Infrastructure/Storage/OutputFileStore.cs:11-36,47-67,76-93`). The CSV and `MemoryStream` buffers owned by the service are cleared in `finally` (`src/Danka.NET.Application/Export/MemorialCsvService.cs:69-77`).
- The pinned tests cover candidate and unresolved output, BOM, formula neutralization, non-overwrite, content change after staging, and absence of a final or staged file on that rejected export (`tests/Danka.NET.Infrastructure.Tests/Storage/MemorialCsvServiceTests.cs:20-63`).

## Limitations

- Per assignment, no build, test, restore, application launch, native execution, or Git command was run. Root's focused test result was still pending during this review.
- Lock/caller cancellation and database role/status change during export were inspected statically through the linked token, final actor read, session commit, and staged-file disposal paths; they were not executed here.
- Spreadsheet behavior beyond the byte-level writer contract was not manually opened in Excel in this review.

Any later source change to these paths requires another review.
