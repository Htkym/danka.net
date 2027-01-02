# Saving a draft

One editor can change its draft while a single save is in flight. The model distinguishes the current revision from a draft edited since dispatch. The timer and an explicit flush can both start a save. There is no fairness assumption. Timing, database failures and IME event order are exercised separately by the coordinator and native adapter tests.

| Action | Implementation | Guarantee |
|---|---|---|
| edit, compose | NotifyDraftChanged, ImeCompositionTracker | Only valid, committed text starts a save. Composition may begin again after dispatch. |
| save, complete, fail | AutoSaveCoordinator | A late success can advance the baseline without replacing newer text. Failure retains the draft. |
| flush, leave | UnsavedChangesCoordinator | Leaving requires completion or an explicit discard. |
| lock_or_invalidate | Reset, session cancellation, editor disposal | Completion after invalidation cannot update the active editor. |

The fixed model explores 52 distinct states. Three variants allow an overwrite after a later edit, dispatch during composition or application after a lock. Each must violate its corresponding invariant.
