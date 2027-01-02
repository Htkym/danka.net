using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Storage;

public sealed partial class WorkspaceProtectionService
{
    public async ValueTask<AutomaticBackupResult> RunDueBackupAsync(MaintenanceTrigger trigger, CancellationToken cancellationToken = default)
    {
        if (trigger is not (MaintenanceTrigger.Startup or MaintenanceTrigger.Scheduled))
            throw new UseCaseException("MAINTENANCE_TRIGGER_INVALID", "自動バックアップの実行契機を確認してください。");
        if (!lifecycle.IsOpen) return new(AutomaticBackupState.WorkspaceClosed);
        if (!await archiveGate.WaitAsync(0, cancellationToken).ConfigureAwait(false)) return new(AutomaticBackupState.Running);
        Guid? runId = null;
        DateTimeOffset? lastSuccess = null;
        string? directory = null;
        try
        {
            await ReconcileInterruptedRunsAsync(cancellationToken).ConfigureAwait(false);
            ProtectionConfiguration configuration;
            Guid recoveryKeyId;
            MaintenanceRun? run = null;
            string? previousError = null;
            await using (var start = await transactions.BeginAsync(cancellationToken).ConfigureAwait(false))
            {
                var settings = await start.Protection.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
                configuration = Configuration(settings);
                recoveryKeyId = settings.RecoveryKeyId;
                var last = await start.Protection.GetLatestRunAsync(MaintenanceKind.Backup, null, automaticOnly: true, cancellationToken).ConfigureAwait(false);
                var successful = await start.Protection.GetLatestRunAsync(MaintenanceKind.Backup, MaintenanceStatus.Succeeded, automaticOnly: true, cancellationToken).ConfigureAwait(false);
                lastSuccess = successful?.FinishedAtUtc;
                directory = configuration.BackupDirectory;
                if (directory is null) return new(AutomaticBackupState.NotConfigured, lastSuccess);
                if (last is not null && clock.GetUtcNow() < last.StartedAtUtc.AddMinutes(configuration.BackupIntervalMinutes))
                    previousError = last.ErrorCode;
                else
                {
                    run = NewRun(MaintenanceKind.Backup, trigger, start.ContentChangeSequence, "");
                    run.OutputReference = Path.Combine(directory, $"danka-{start.DatasetId:N}-{run.Id:N}.dankabackup");
                    start.Protection.Add(run);
                    start.CommitMaintenance([Audit(run, "Start", null)], cancellationToken);
                    runId = run.Id;
                }
            }
            if (run is null)
                return await CheckDestinationAsync(AutomaticBackupState.NotDue, previousError).ConfigureAwait(false);

            await using (var staged = await archives.StageBackupAsync(run.OutputReference!, cancellationToken).ConfigureAwait(false))
            await using (var final = await transactions.BeginAsync(cancellationToken).ConfigureAwait(false))
            {
                var current = await final.Protection.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
                if (current.RecoveryKeyId != recoveryKeyId || current.Id != configuration.Id ||
                    current.BackupTarget != configuration.BackupDirectory || current.BackupIntervalMinutes != configuration.BackupIntervalMinutes ||
                    current.RetainedBackupCount != configuration.RetainedBackupCount)
                    throw new UseCaseException("BACKUP_SETTINGS_CHANGED", "バックアップの設定が変更されています。");
                var record = await RequiredRunAsync(final, run.Id, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                staged.Complete(() =>
                {
                    Succeed(record, staged.Result);
                    final.CommitMaintenance([Audit(record, "Complete", null)], CancellationToken.None);
                });
                lastSuccess = record.FinishedAtUtc;
            }
            // Release the staging DELETE handle before locking the newly published file against removal during retention.
            var warning = await PruneAsync(configuration, run.Id, cancellationToken).ConfigureAwait(false);
            return new(AutomaticBackupState.Succeeded, lastSuccess, warning);
        }
        catch (OperationCanceledException error)
        {
            if (runId is { } id) await RecordFailureAsync(id, error).ConfigureAwait(false);
            throw;
        }
        catch (Exception error)
        {
            if (runId is { } id) await RecordFailureAsync(id, error).ConfigureAwait(false);
            return await CheckDestinationAsync(AutomaticBackupState.Failed, "AUTO_BACKUP_FAILED").ConfigureAwait(false);
        }
        finally { archiveGate.Release(); }

        async ValueTask<AutomaticBackupResult> CheckDestinationAsync(AutomaticBackupState state, string? error)
        {
            if (directory is not null && !await archives.IsBackupDirectoryAvailableAsync(directory, cancellationToken).ConfigureAwait(false))
                error = AutomaticBackupResult.DestinationUnavailable;
            return new(state, lastSuccess, error);
        }
    }

    private async Task<string?> PruneAsync(ProtectionConfiguration configuration, Guid runId, CancellationToken token)
    {
        try
        {
            MaintenanceRunDetails[] candidates;
            await using (var read = await transactions.BeginAsync(token).ConfigureAwait(false))
                candidates = (await read.Protection.ListAutomaticBackupsAsync(token).ConfigureAwait(false)).Select(Details).ToArray();
            var result = await archives.PruneAutomaticBackupsAsync(configuration.BackupDirectory!, runId, candidates, configuration.RetainedBackupCount, token).ConfigureAwait(false);
            if (result.DeletedRunIds.Count == 0 && result.WarningCode is null) return null;
            await using var update = await transactions.BeginAsync(CancellationToken.None).ConfigureAwait(false);
            foreach (var id in result.DeletedRunIds)
            {
                var removed = await RequiredRunAsync(update, id, CancellationToken.None).ConfigureAwait(false);
                if (id == runId || removed.Kind != MaintenanceKind.Backup || removed.TriggerKind == MaintenanceTrigger.Manual || removed.Status != MaintenanceStatus.Succeeded)
                    throw new UseCaseException("BACKUP_RETENTION_INVALID", "保持世代の記録を確認できません。");
                removed.OutputReference = null;
            }
            var latest = await RequiredRunAsync(update, runId, CancellationToken.None).ConfigureAwait(false);
            latest.ErrorCode = result.WarningCode;
            update.CommitMaintenance([Audit(latest, "Retention", null)], CancellationToken.None);
            return result.WarningCode;
        }
        catch
        {
            try
            {
                await using var update = await transactions.BeginAsync(CancellationToken.None).ConfigureAwait(false);
                var latest = await RequiredRunAsync(update, runId, CancellationToken.None).ConfigureAwait(false);
                latest.ErrorCode = "BACKUP_RETENTION_FAILED";
                update.CommitMaintenance([Audit(latest, "Retention", null)], CancellationToken.None);
            }
            catch { /* A verified backup remains successful even if recording the retention warning fails. */ }
            return "BACKUP_RETENTION_FAILED";
        }
    }
}
