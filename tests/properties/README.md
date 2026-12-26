# Workspace lifetime

`WorkspaceLifetime.spock` models one interactive read, one independent backup, a session lock and workspace closure. The read and backup may repeat but at most one of each is active. No fairness is assumed. The model checks safety and deadlock freedom, not throughput or cryptography.

| Action | Implementation | Guarantee |
|---|---|---|
| begin_read, end_read | WorkspaceExecutor.ReadAsync, SqliteWorkspaceTransaction.FinishAsync | Recheck access after ending the snapshot. Never return a result after cancellation or a change of session. |
| begin_backup, end_backup | LocalWorkspaceManager.UseWorkspaceAsync, WorkspaceSnapshot.CreateAsync | Closing waits for the last active operation. The independent backup can run while locked. |
| lock_session | AuthenticationSession.DetachSessionLocked, LocalWorkspaceManager.StartSession, EncryptedDatasetDatabase.Return | Evict idle connections and reject returns from the prior session. Clear keys when outstanding operations release them. |
| close, dispose | LocalWorkspaceManager.DisposeAsync, CloseAsync | Reject new work and release the file only after both leases drain. |

`bug_stale_read` removes the cancellation check. Its shortest counterexample starts a read, locks the session and returns data. The fixed model explores 22 distinct states. The implementation checks are in `LocalWorkspaceManagerTests` and `WorkspaceExecutorTests`. Cancellation before commit aborts the operation. A completed commit keeps its receipt even if cancellation follows.
