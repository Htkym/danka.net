using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;

namespace Danka.NET.Infrastructure.Storage;

public sealed partial class WorkspaceArchiveWriter
{
    public ValueTask<bool> IsBackupDirectoryAvailableAsync(string directory, CancellationToken cancellationToken) =>
        workspaces.UseWorkspaceAsync((workspace, _) =>
        {
            try
            {
                ValidateBackupDirectory(workspace, directory);
                return ValueTask.FromResult(true);
            }
            catch (Exception error) when (error is UseCaseException or IOException or UnauthorizedAccessException)
            {
                return ValueTask.FromResult(false);
            }
        }, cancellationToken);

    public ValueTask<BackupRetentionResult> PruneAutomaticBackupsAsync(string directory, Guid newestRunId,
        IReadOnlyList<MaintenanceRunDetails> completedRuns, int retainedCount, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completedRuns);
        ArgumentOutOfRangeException.ThrowIfLessThan(retainedCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(retainedCount, 1000);
        if (newestRunId == Guid.Empty) throw new ArgumentException("A completed backup run is required.", nameof(newestRunId));
        return new(Task.Run(async () =>
        {
            try
            {
                return await workspaces.UseWorkspaceAsync((workspace, token) =>
                    PruneAsync(workspace, directory, newestRunId, completedRuns, retainedCount, token), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return new BackupRetentionResult([], "BACKUP_RETENTION_CANCELLED"); }
            catch { return new BackupRetentionResult([], "BACKUP_RETENTION_FAILED"); }
        }));
    }

    private static async ValueTask<BackupRetentionResult> PruneAsync(WorkspaceHandle workspace, string directory, Guid newestRunId,
        IReadOnlyList<MaintenanceRunDetails> completedRuns, int retainedCount, CancellationToken cancellationToken)
    {
        var target = ValidateBackupDirectory(workspace, directory);
        var runs = completedRuns.Where(run => IsAutomaticBackup(run) && HasExpectedOutputReference(run, target, workspace.DatasetId))
            .GroupBy(run => run.Id).Select(group => group.First()).ToArray();
        if (!runs.Any(run => run.Id == newestRunId)) return new([], "BACKUP_RETENTION_FAILED");

        var deleted = new List<Guid>();
        var keepHandles = new List<FileStream>();
        byte[]? key = null;
        try
        {
            key = workspace.Keys.BackupKey.ToArray();
            await using var newest = OutputFileStore.OpenForVerifiedDeletion(BackupPath(target, workspace.DatasetId, newestRunId));
            await VerifyBackupAsync(newest, workspace.DatasetId, key, cancellationToken, runs.Single(run => run.Id == newestRunId).VerificationJson).ConfigureAwait(false);

            var previous = runs.Where(run => run.Id != newestRunId)
                .OrderByDescending(run => run.StartedAtUtc).ThenBy(run => run.Id).ToArray();
            var missingKeptCopy = false;
            foreach (var run in previous.Take(retainedCount - 1))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var kept = OutputFileStore.OpenForVerifiedDeletion(BackupPath(target, workspace.DatasetId, run.Id));
                    keepHandles.Add(kept);
                    await VerifyBackupAsync(kept, workspace.DatasetId, key, cancellationToken, run.VerificationJson).ConfigureAwait(false);
                }
                catch (FileNotFoundException) { deleted.Add(run.Id); missingKeptCopy = true; }
                catch (DirectoryNotFoundException) { deleted.Add(run.Id); missingKeptCopy = true; }
            }
            // A record is not a recoverable copy. Reconcile missing keep slots before considering older valid files.
            if (missingKeptCopy) return new(deleted, "BACKUP_RETENTION_FAILED");
            var discard = previous.Skip(retainedCount - 1);
            foreach (var run in discard)
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await using var candidate = OutputFileStore.OpenForVerifiedDeletion(BackupPath(target, workspace.DatasetId, run.Id));
                    await VerifyBackupAsync(candidate, workspace.DatasetId, key, cancellationToken, run.VerificationJson).ConfigureAwait(false);
                    OutputFileStore.DeleteOwned(candidate.SafeFileHandle);
                    deleted.Add(run.Id);
                }
                catch (FileNotFoundException) { deleted.Add(run.Id); }
                catch (DirectoryNotFoundException) { deleted.Add(run.Id); }
                catch (OperationCanceledException)
                {
                    return new(deleted, "BACKUP_RETENTION_CANCELLED");
                }
                catch
                {
                    return new(deleted, "BACKUP_RETENTION_FAILED");
                }
            }
            return new(deleted);
        }
        catch (OperationCanceledException) { return new(deleted, "BACKUP_RETENTION_CANCELLED"); }
        catch { return new(deleted, "BACKUP_RETENTION_FAILED"); }
        finally
        {
            foreach (var kept in keepHandles) kept.Dispose();
            if (key is not null) CryptographicOperations.ZeroMemory(key);
        }
    }

    internal static async Task<int> InspectBackupsAsync(WorkspaceHandle workspace, string directory, IReadOnlyList<MaintenanceRun> runs, CancellationToken token)
    {
        var target = ValidateBackupDirectory(workspace, directory);
        var key = workspace.Keys.BackupKey.ToArray();
        var count = 0;
        try
        {
            foreach (var run in runs)
            {
                token.ThrowIfCancellationRequested();
                var path = BackupPath(target, workspace.DatasetId, run.Id);
                if (!string.Equals(run.OutputReference, path, StringComparison.OrdinalIgnoreCase)) continue;
                await using var file = OutputFileStore.OpenForVerifiedDeletion(path);
                if (run.VerificationJson is not null)
                    await VerifyBackupAsync(file, workspace.DatasetId, key, token, run.VerificationJson).ConfigureAwait(false);
                await VerifyBackupAsync(file, workspace.DatasetId, key, token).ConfigureAwait(false);
                count++;
            }
            return count;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static bool IsAutomaticBackup(MaintenanceRunDetails run) => run.Id != Guid.Empty && run.Kind == MaintenanceKind.Backup &&
        run.Trigger is MaintenanceTrigger.Scheduled or MaintenanceTrigger.Startup && run.Status == MaintenanceStatus.Succeeded;

    private static bool HasExpectedOutputReference(MaintenanceRunDetails run, string directory, Guid datasetId)
    {
        if (string.IsNullOrWhiteSpace(run.OutputReference) || !Path.IsPathFullyQualified(run.OutputReference)) return false;
        try
        {
            return Path.GetFullPath(run.OutputReference).Equals(BackupPath(directory, datasetId, run.Id), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    internal static async Task VerifyBackupAsync(FileStream stream, Guid datasetId, byte[] key, CancellationToken cancellationToken, string? verification = null)
    {
        if (verification is not null)
        {
            if (verification != ProtectedArchive.BackupVerification(stream, datasetId, key, cancellationToken))
                throw new InvalidDataException("The file does not match its verified backup run.");
            return;
        }
        var header = await ProtectedArchive.ReadHeaderAsync(stream, cancellationToken).ConfigureAwait(false);
        if (header.Kind != ArchiveKind.Backup || header.DatasetId != datasetId) throw new InvalidDataException("Unexpected backup archive.");
        await ProtectedArchive.ReadAsync(stream, header, key, static (_, input, token) => input.CopyToAsync(Stream.Null, token), cancellationToken).ConfigureAwait(false);
    }

    private static string ValidateBackupDirectory(WorkspaceHandle workspace, string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory)) throw InvalidRetentionDirectory();
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { throw InvalidRetentionDirectory(); }
        if (full.StartsWith(@"\\", StringComparison.Ordinal) || PathStartsWith(full, workspace.DirectoryPath) ||
            new DriveInfo(Path.GetPathRoot(full)!).DriveType is not (DriveType.Fixed or DriveType.Removable)) throw InvalidRetentionDirectory();
        for (DirectoryInfo? current = new(full); current is not null; current = current.Parent)
            if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0) throw InvalidRetentionDirectory();
        return full;
    }

    private static bool PathStartsWith(string path, string ancestor)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ancestor));
        return path.Equals(root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string BackupPath(string directory, Guid datasetId, Guid runId) =>
        Path.Combine(directory, $"danka-{datasetId:N}-{runId:N}.dankabackup");

    private static UseCaseException InvalidRetentionDirectory() => new("ARCHIVE_PATH_INVALID", "出力先のフォルダーを確認してください。");
}
