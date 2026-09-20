using Danka.NET.Application.Common;
using Danka.NET.Application.Security;

namespace Danka.NET.Application.Storage;

/// <summary>Interactive archive writes are authorized before preparation and again at the final file promotion.</summary>
public sealed class WorkspaceProtectionService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, IWorkspaceArchiveWriter archives)
{
    public ValueTask<WorkspaceArchiveResult> BackupAsync(string destination, CancellationToken cancellationToken = default)
    {
        ValidatePath(destination, ".dankabackup");
        return WriteAsync(Permission.BackupOrRestore, token => archives.StageBackupAsync(destination, token), cancellationToken);
    }

    public ValueTask<WorkspaceArchiveResult> ExportPortableAsync(string destination, string recoveryCode, bool personalDataExportConfirmed,
        CancellationToken cancellationToken = default)
    {
        if (!personalDataExportConfirmed) throw new UseCaseException("PERSONAL_DATA_EXPORT_NOT_CONFIRMED", "全データの持ち出しと保存先を確認してください。");
        ValidatePath(destination, ".dankaexport");
        return WriteAsync(Permission.PortableExportOrImport, token => archives.StagePortableAsync(destination, recoveryCode, token), cancellationToken);
    }

    private async ValueTask<WorkspaceArchiveResult> WriteAsync(Permission permission, Func<CancellationToken, ValueTask<IStagedWorkspaceArchive>> stage,
        CancellationToken cancellationToken)
    {
        var lease = session.Capture(permission);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        await using (var read = await transactions.BeginAsync(token).ConfigureAwait(false))
        {
            var actor = await read.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
            session.Commit(lease, permission, actor, static () => true);
        }
        await using var staged = await stage(token).ConfigureAwait(false);
        await using var final = await transactions.BeginAsync(token).ConfigureAwait(false);
        var current = await final.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
        return session.Commit(lease, permission, current, () =>
        {
            token.ThrowIfCancellationRequested();
            staged.Complete();
            return staged.Result;
        });
    }

    private static void ValidatePath(string destination, string extension)
    {
        if (!Path.IsPathFullyQualified(destination) || !string.Equals(Path.GetExtension(destination), extension, StringComparison.OrdinalIgnoreCase))
            throw new UseCaseException("ARCHIVE_PATH_INVALID", "保存先とファイルの種類を確認してください。");
    }
}
