namespace Danka.NET.Application.Storage;

public interface IWorkspaceArchiveWriter
{
    ValueTask<bool> IsBackupDirectoryAvailableAsync(string directory, CancellationToken cancellationToken);
    ValueTask<IStagedWorkspaceArchive> StageBackupAsync(string destination, CancellationToken cancellationToken);
    ValueTask<IStagedWorkspaceArchive> StagePortableAsync(string destination, string recoveryCode, CancellationToken cancellationToken);
    ValueTask<BackupRetentionResult> PruneAutomaticBackupsAsync(string directory, Guid newestRunId,
        IReadOnlyList<MaintenanceRunDetails> completedRuns, int retainedCount, CancellationToken cancellationToken);
}
