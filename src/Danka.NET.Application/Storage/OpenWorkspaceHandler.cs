using Zendiator;

namespace Danka.NET.Application.Storage;

[Handler]
public sealed class OpenWorkspaceHandler(IWorkspaceLifecycle workspace) : ICommandHandler<OpenWorkspace>
{
    public async ValueTask<Unit> HandleAsync(OpenWorkspace request, CancellationToken cancellationToken)
    {
        await workspace.OpenAsync(request.Directory, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
