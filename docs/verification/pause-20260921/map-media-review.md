# map-media-review revision 3

## Fixed scope

- Status: `completed`; acceptance remains with Root.
- Snapshot manifest SHA-256: `B503E895AF0306DF22004A71A7CC1D811D599D62F42CFCE6D934D32A892D6286`
- Supplied snapshot HEAD: `1402839c9a9f6e0e3943fe39f205023691f07689`
- All five target files matched the manifest before inspection and after report creation.
- Build log SHA-256: `B43D6CA572504DC13299C1CB801DB523BA0788941641D6E7B316D1D6044F6440`; the supplied log reports 8 projects, 0 errors, and 0 warnings.
- Focused test log SHA-256: `D651289E020A9AA2DACAE56BD9A82EE14D1161C330F38BB57EB22750002B6DFD`; the supplied log reports 1 test passed in 3 projects with 0 warnings.

## Findings

### Medium: a committed image import can become an unrecoverable unreferenced private asset

- Location: `src/Danka.NET.Presentation/Maps/MapEditor.Media.cs:158-170`; supporting contracts `src/Danka.NET.Presentation/WorkspaceEditor.cs:59-77` and `src/Danka.NET.Application/Assets/MapImageService.cs:27-67`.
- Trigger: `ImportMapImage` commits its operation receipt, original image, and safe derivative, then the editor activation or session lease becomes invalid before the continuation reaches `Apply(lease, () => SetBackground(...))`.
- Actual: `Apply` throws, the picked buffer is disposed, and `ImportBackgroundAsync` loses both the generated operation ID and `ImageImportResult`. Neither asset is attached to the draft, but both committed encrypted assets remain, including the internally preserved original and its filename. Retrying generates a new operation ID and imports another pair.
- Expected: a completed import must either remain recoverable for attachment with the same operation ID/result or have an explicit cleanup path when the editor can no longer apply it.
- Existing defenses: pre-commit cancellation rolls back descriptors, same-operation retries are idempotent, and caller/service plaintext buffers are zeroed. Those defenses do not cover the post-commit/pre-Apply handoff. No presentation test exercises this order.

### Medium: editing after an uncertain save leaves the map draft unable to reconcile through the instructed refresh

- Location: `src/Danka.NET.Presentation/Maps/MapEditor.cs:125-175,512-528`.
- Trigger: `SaveMapDraft` commits, but `ReloadAfterMutationAsync` fails or is canceled before its final `Apply`; the user then changes any field and selects `一覧を更新` as directed by `SAVE_CONFIRMATION_REQUIRED`.
- Actual: the failed post-commit reload leaves `pendingSave` and `saveRequiresConfirmation` set. Changed input no longer matches the retained request, so the next save throws `SAVE_CONFIRMATION_REQUIRED`. Refresh reads the document/revision, but the `IsEditing && HasDraft` branch preserves the local model and never reconciles or clears the pending request, expected revisions, or confirmation flag. Selecting the same document also returns early, and leaving the editor routes back through the blocked save. Recovery requires restoring the exact old request or resetting the editor/session, which can discard the later input.
- Expected: the advertised refresh path must determine whether the retained operation committed and then either load that result or release the draft for a new save while preserving later input.
- Existing defense: retrying without changing input reuses the original operation ID and can replay the receipt. Initial known `UseCaseException` failures clear the request. The changed-input recovery path has no corresponding defense or focused test.

### Medium: the visitor background can be marked viewed while no meaningful image is visible

- Location: `src/Danka.NET.Presentation/Maps/MapEditor.Media.cs:73-94`; `src/Danka.NET.UI.WinUI/MapEditorView.Media.cs:148-165`; `src/Danka.NET.UI.WinUI/MapEditorView.xaml:49-52`.
- Trigger: save a visitor background with a finite but far-off-canvas offset, or with the allowed `0.0001` scale on a small image; reload with the internal layer selected, then switch `BackgroundDisplayIndex` to the visitor layer.
- Actual: transform validation accepts every finite offset and every positive scale. `MarkVisitorBackgroundViewedIfVisible` requires only the visitor index, a non-null source, and owner visibility. It does not require the rendered bounds to intersect the canvas/viewport or have a reviewable size, so it sets `visitorBackgroundViewed` and enables approval once a reason is entered even though the image contents were not inspectable.
- Expected: the approval prerequisite must represent a view in which the visitor image is actually reviewable, or the transform rules must guarantee that condition.
- Existing defenses: hidden-layer selection, stale asset tickets, inactive screens, and cross-owner sessions do not mark the image viewed; approval remains placement-digest bound in the application layer. Those checks do not establish actual visual exposure. Native clipping and pixel visibility were not executed, but the source-level counterexample uses positions and sizes outside any practical viewport.

## Inspected paths without another High or Medium finding

- Concurrent internal/visitor loads use per-layer loading IDs and monotonically increasing tickets. Asset change, unload, owner change, or deactivation invalidates stale completions before assigning a source.
- Loaded image plaintext is copied for WinUI decoding and both the application buffer and temporary copy are zeroed on disposal/finally.
- Visitor viewing is not recorded merely because the hidden visitor layer loads; the selected visitor index and a decoded source are required.
- Guide export freezes revision ID, shape ID, background choice, entrance, and arrow points before preview, then uses the same values for export and rechecks the local published selection after confirmation and path selection.
- NumberBox `NaN`/infinity and nonpositive scale/canvas values are rejected and the displayed value is restored. Rectangle validation also rejects nonfinite and out-of-bounds values.

## Limitations

- No build, test, restore, native launch, Git operation, source edit, or configuration edit was performed by this reviewer. The two supplied verification logs were inspected rather than rerun.
- The focused test name and assertions are not present in the filtered log, so its exact coverage is unverified.
- No native WinUI run verified NumberBox event ordering, picker/dialog cancellation, image clipping, session-lock frame timing, or visitor-image visibility. Backend asset/PDF and CSV behavior was outside this assigned review and was reviewed independently.
- The fixed manifest provides file content, not a comparison baseline. Findings are current-snapshot defects and are not attributed to a particular prior edit.

Affected areas need review again after changes.
