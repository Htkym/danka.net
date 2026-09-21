using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed class RunDueBackupHandler(WorkspaceProtectionService service) : ICommandHandler<RunDueBackup, AutomaticBackupResult>
{
    public ValueTask<AutomaticBackupResult> HandleAsync(RunDueBackup request, CancellationToken cancellationToken) => service.RunDueBackupAsync(request.Trigger, cancellationToken);
}
