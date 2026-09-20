# Export UI critical review revision 1

## Fixed target

- Repository: `D:/gitroot/danka.net`
- Supplied HEAD: `1402839`
- Snapshot: `artifacts/fleet-mvp/export-ui-review-input-1.json`
- Snapshot SHA-256: `5CE9532BD69D4FF364E50B6B955F832EC2C9975548C2253067E7BE222EA5ED0` (matched)
- All twelve listed files matched their pinned SHA-256 values before review.

## Result

No confirmed High or Medium findings in the bounded scope.

## Evidence

### Memorial CSV UI

- CSV is enabled only for a readable active editor, a current user whose role has `ExportMemorialCsv`, and a retained batch matching the selected confirmed rule/version and target year (`src/Danka.NET.Presentation/Memorial/MemorialEditor.cs:98-107,259-260`). Changes to the target year immediately invalidate the command state.
- Candidate calculation stores the complete `MemorialCandidateBatch` while limiting only the displayed candidate and unresolved lists to 100 rows; the UI explicitly says that the CSV contains all rows (`MemorialEditor.cs:217-242`). Export sends the batch rule ID, target year, and input sequence to the previously accepted backend, which recalculates from all repository inputs (`MemorialEditor.cs:245-256`).
- Export runs inside the editor's serialized activation scope, obtains an export lease before interaction, requires a plaintext personal-data confirmation, rechecks the lease after confirmation, treats picker cancellation as no action, and rechecks the retained batch after the picker (`MemorialEditor.cs:245-256`; `src/Danka.NET.Presentation/WorkspaceEditor.cs:59-77,137-168`).
- Lock or owner change clears the private calculated batch/lists, and `CanExportCsv` is explicitly notified on clear and availability changes (`MemorialEditor.cs:262-283,397-417`; `WorkspaceEditor.cs:104-124`). The XAML binds the save button to that condition and disables the editor while an operation is active (`src/Danka.NET.UI.WinUI/MemorialEditorView.xaml:10,103-112`).

### Visitor guide preview

- Preview and export share `SnapshotAsync`; both require the currently published revision of the active document, the selected live and confirmed unrestricted burial space, matching verification evidence/digest, valid safe assets, and a current approved visitor background when requested (`src/Danka.NET.Application/Maps/VisitorGuideService.cs:92-147`).
- Preview captures `ExportVisitorGuide` permission, links caller/session cancellation, checks the database actor before reading, renders outside the transaction, then reopens the source and compares the full `GuideIdentity` before a final latest-actor/session/permission gate (`VisitorGuideService.cs:13-47`). Failure clears the rendered PDF, and success transfers ownership to an `IDisposable` preview whose disposal zeroes the array (`src/Danka.NET.Application/Maps/VisitorGuidePreview.cs:3-6`).
- As in accepted export, the renderer receives only export-local shape IDs and safe rectangle geometry. Internal business IDs and internal background bytes are not passed to it (`VisitorGuideService.cs:105-142`).

### Native file interaction

- Preview copies from caller-owned `ReadOnlyMemory<byte>` without mutating it, keeps all native input/page/image streams alive through rendering and confirmation, and honors cancellation at copy, PDF load, render, image load, gate wait, and dialog wait (`src/Danka.NET.UI.WinUI/WorkspaceFileInteraction.cs:16-41`).
- `WorkspaceInteraction.ShowAsync` serializes content dialogs with a process-wide semaphore, registers cancellation to hide the active dialog on its dispatcher, checks cancellation again after close, and always releases the gate (`src/Danka.NET.UI.WinUI/WorkspaceInteraction.cs:80-92`). Close/Escape maps to false for guide confirmation.
- Image and output pickers receive the operation cancellation token. Image bytes become a disposable caller-owned object only after a complete read, and partial/failing reads are zeroed. Output cancellation returns null, while the output service remains responsible for create/no-overwrite semantics (`WorkspaceFileInteraction.cs:44-76`; `src/Danka.NET.Presentation/PickedImage.cs:5-9`).

## Existing verification inspected

- `artifacts/fleet-mvp/csv-preview-test-2.log`: reported 3 tests passed, 0 warnings.
- `artifacts/fleet-mvp/memorial-csv-ui-test-1.log`: reported 1 test passed, 0 warnings.
- The pinned tests exercise preview-safe geometry and ownership, no output from preview, current-source/permission/lock rejection for export, CSV condition invalidation, and a successful UI export (`tests/Danka.NET.Infrastructure.Tests/Storage/VisitorGuideServiceTests.cs:16-73`; `tests/Danka.NET.Presentation.Tests/WorkspaceViewModelTests.cs:138-170`).

## Limitations

- Per assignment, no build, test, restore, native run, or Git command was executed. The native preview build was pending, so WinUI API compilation and actual picker/PDF-render/dialog behavior remain unverified here.
- No presentation caller for the preview API is in this fixed scope; its later MapEditor integration must own `VisitorGuidePreview` with `using`, keep the operation token linked through confirmation, and avoid retaining `PdfBytes` after disposal.
- MapEditor media integration and the planned `OutputFileStore` streaming change were explicitly outside this review.

Any later source change to these paths requires another review.
