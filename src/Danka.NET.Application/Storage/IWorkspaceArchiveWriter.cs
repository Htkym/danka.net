namespace Danka.NET.Application.Storage;

public interface IWorkspaceArchiveWriter
{
    ValueTask<IStagedWorkspaceArchive> StageBackupAsync(string destination, CancellationToken cancellationToken);
    ValueTask<IStagedWorkspaceArchive> StagePortableAsync(string destination, string recoveryCode, CancellationToken cancellationToken);
}
