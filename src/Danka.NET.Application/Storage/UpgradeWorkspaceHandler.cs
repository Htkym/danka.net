using Zendiator;
namespace Danka.NET.Application.Storage;
public sealed class UpgradeWorkspaceHandler(IWorkspaceLifecycle workspace) : ICommandHandler<UpgradeWorkspace>
{
    public async ValueTask<Unit> HandleAsync(UpgradeWorkspace request, CancellationToken cancellationToken)
    {
        await workspace.UpgradeAsync(request.Directory, request.AdministratorLogin, request.AdministratorPassword, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
