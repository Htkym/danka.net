using Zendiator;

namespace Danka.NET.Application.Storage;

[Handler]
public sealed class RestoreWorkspaceHandler(IWorkspaceLifecycle workspace) : ICommandHandler<RestoreWorkspace, WorkspaceCreationResult>
{
    public ValueTask<WorkspaceCreationResult> HandleAsync(RestoreWorkspace request, CancellationToken cancellationToken) =>
        workspace.RestoreAsync(request.Directory, request.Setup, cancellationToken, request.ConfirmRecoveryCode);
}
