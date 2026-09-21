using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed class CreateBackupHandler(WorkspaceProtectionService protection) : ICommandHandler<CreateBackup, WorkspaceArchiveResult>
{
    public ValueTask<WorkspaceArchiveResult> HandleAsync(CreateBackup request, CancellationToken cancellationToken) =>
        protection.BackupAsync(request.Destination, cancellationToken);
}
