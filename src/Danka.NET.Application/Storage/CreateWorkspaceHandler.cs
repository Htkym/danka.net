using Zendiator;

namespace Danka.NET.Application.Storage;

[Handler]
public sealed class CreateWorkspaceHandler(IWorkspaceLifecycle workspace) : ICommandHandler<CreateWorkspace, WorkspaceCreationResult>
{
    public ValueTask<WorkspaceCreationResult> HandleAsync(CreateWorkspace request, CancellationToken cancellationToken) => workspace.CreateAsync(request.Directory, request.Setup, cancellationToken);
}
