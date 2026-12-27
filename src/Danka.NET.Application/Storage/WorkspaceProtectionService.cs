using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Storage;

/// <summary>Serializes archive work; interactive operations check authority again at publication.</summary>
public sealed partial class WorkspaceProtectionService(IWorkspaceTransactionFactory transactions, AuthenticationSession session,
    IWorkspaceArchiveWriter archives, IWorkspaceLifecycle lifecycle, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim archiveGate = new(1, 1);
    private bool reconciled;

    public ValueTask<WorkspaceArchiveResult> BackupAsync(string destination, CancellationToken cancellationToken = default)
    {
        ValidatePath(destination, ".dankabackup");
        return WriteInteractiveAsync(destination, MaintenanceKind.Backup, Permission.BackupOrRestore, token => archives.StageBackupAsync(destination, token), cancellationToken);
    }

    public ValueTask<WorkspaceArchiveResult> ExportPortableAsync(string destination, string recoveryCode, bool personalDataExportConfirmed,
        CancellationToken cancellationToken = default)
    {
        if (!personalDataExportConfirmed) throw new UseCaseException("PERSONAL_DATA_EXPORT_NOT_CONFIRMED", "全データの持ち出しと保存先を確認してください。");
        ValidatePath(destination, ".dankaexport");
        return WriteInteractiveAsync(destination, MaintenanceKind.PortableExport, Permission.PortableExportOrImport,
            token => archives.StagePortableAsync(destination, recoveryCode, token), cancellationToken);
    }

    private async ValueTask<WorkspaceArchiveResult> WriteInteractiveAsync(string destination, MaintenanceKind kind, Permission permission,
        Func<CancellationToken, ValueTask<IStagedWorkspaceArchive>> stage, CancellationToken cancellationToken)
    {
        var lease = session.Capture(permission);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        await archiveGate.WaitAsync(token).ConfigureAwait(false);
        Guid? runId = null;
        try
        {
            await ReconcileInterruptedRunsAsync(token).ConfigureAwait(false);
            await using (var start = await transactions.BeginAsync(token).ConfigureAwait(false))
            {
                var actor = await start.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
                var run = NewRun(kind, MaintenanceTrigger.Manual, start.ContentChangeSequence, destination);
                start.Protection.Add(run);
                session.Commit(lease, permission, actor, () =>
                {
                    start.CommitMaintenance([Audit(run, "Start", lease.User.UserId)], token);
                    return true;
                });
                runId = run.Id;
            }
            await using var staged = await stage(token).ConfigureAwait(false);
            await using var final = await transactions.BeginAsync(token).ConfigureAwait(false);
            var current = await final.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
            var record = await RequiredRunAsync(final, runId.Value, token).ConfigureAwait(false);
            return session.Commit(lease, permission, current, () =>
            {
                token.ThrowIfCancellationRequested();
                staged.Complete(() =>
                {
                    Succeed(record, staged.Result);
                    // Accept the owned output only after its success record is durable; disposal rolls it back on failure.
                    final.CommitMaintenance([Audit(record, "Complete", lease.User.UserId)], CancellationToken.None);
                });
                return staged.Result;
            });
        }
        catch (Exception error)
        {
            if (runId is { } id) await RecordFailureAsync(id, error).ConfigureAwait(false);
            throw;
        }
        finally { archiveGate.Release(); }
    }

    private async Task ReconcileInterruptedRunsAsync(CancellationToken token)
    {
        if (reconciled) return;
        await using var transaction = await transactions.BeginAsync(token).ConfigureAwait(false);
        var interrupted = await transaction.Protection.ListRunningRunsAsync(token).ConfigureAwait(false);
        foreach (var run in interrupted)
        {
            run.Status = MaintenanceStatus.Interrupted; run.FinishedAtUtc = clock.GetUtcNow(); run.ErrorCode = "MAINTENANCE_INTERRUPTED";
        }
        if (interrupted.Count != 0) transaction.CommitMaintenance(interrupted.Select(run => Audit(run, "Interrupted", null)).ToArray(), token);
        reconciled = true;
    }

    private MaintenanceRun NewRun(MaintenanceKind kind, MaintenanceTrigger trigger, long sequence, string destination) => new()
    {
        Id = Guid.NewGuid(), Kind = kind, TriggerKind = trigger, SnapshotSequence = sequence, StartedAtUtc = clock.GetUtcNow(),
        Status = MaintenanceStatus.Running, OutputReference = destination
    };

    private void Succeed(MaintenanceRun run, WorkspaceArchiveResult result)
    {
        run.Status = MaintenanceStatus.Succeeded; run.SnapshotSequence = result.SnapshotContentSequence;
        run.FinishedAtUtc = clock.GetUtcNow(); run.ErrorCode = null;
        run.VerificationJson = result.VerificationJson;
    }

    private async Task RecordFailureAsync(Guid id, Exception error)
    {
        try
        {
            await using var transaction = await transactions.BeginAsync(CancellationToken.None).ConfigureAwait(false);
            var run = await transaction.Protection.GetRunAsync(id, CancellationToken.None).ConfigureAwait(false);
            if (run is not { Status: MaintenanceStatus.Running }) return;
            run.Status = error is OperationCanceledException ? MaintenanceStatus.Interrupted : MaintenanceStatus.Failed;
            run.FinishedAtUtc = clock.GetUtcNow();
            run.ErrorCode = error is OperationCanceledException ? "MAINTENANCE_CANCELLED" : "ARCHIVE_WRITE_FAILED";
            transaction.CommitMaintenance([Audit(run, "Failed", null)], CancellationToken.None);
        }
        catch { /* Preserve the original error. A retained Running record is reconciled on the next application start. */ }
    }

    private AuditEvent Audit(MaintenanceRun run, string phase, Guid? userId) => new()
    {
        Id = Guid.NewGuid(), OperationId = run.Id, ActorKind = userId.HasValue ? ActorKind.User : ActorKind.System, ActorUserId = userId,
        OccurredAtUtc = clock.GetUtcNow(), EntityType = nameof(MaintenanceRun), EntityId = run.Id, Action = "Maintenance." + phase,
        BeforeAfterJson = JsonSerializer.Serialize(new { formatVersion = 1, run.Kind, run.TriggerKind, run.Status, run.SnapshotSequence, run.ErrorCode })
    };

    private static async ValueTask<MaintenanceRun> RequiredRunAsync(IWorkspaceTransaction transaction, Guid id, CancellationToken token) =>
        await transaction.Protection.GetRunAsync(id, token).ConfigureAwait(false) ?? throw new UseCaseException("MAINTENANCE_RECORD_MISSING", "保全の実行記録を確認できません。");

    private static MaintenanceRunDetails Details(MaintenanceRun run) => new(run.Id, run.Kind, run.TriggerKind, run.Status,
        run.SnapshotSequence, run.StartedAtUtc, run.FinishedAtUtc, run.OutputReference, run.ErrorCode, run.VerificationJson);

    private static void ValidatePath(string destination, string extension)
    {
        if (!Path.IsPathFullyQualified(destination) || !string.Equals(Path.GetExtension(destination), extension, StringComparison.OrdinalIgnoreCase))
            throw new UseCaseException("ARCHIVE_PATH_INVALID", "保存先とファイルの種類を確認してください。");
    }
}
