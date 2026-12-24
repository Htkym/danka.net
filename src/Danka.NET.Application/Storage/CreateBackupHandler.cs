using Zendiator;

namespace Danka.NET.Application.Storage;

[Handler]
public sealed class CreateBackupHandler(WorkspaceProtectionService protection) : ICommandHandler<CreateBackup, WorkspaceArchiveResult>
{
    public ValueTask<WorkspaceArchiveResult> HandleAsync(CreateBackup request, CancellationToken cancellationToken) =>
        protection.BackupAsync(request.Destination, cancellationToken);
}
