using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed record CreateWorkspace(string Directory, WorkspaceSetup Setup) : ICommand<WorkspaceCreationResult>
{
    public override string ToString() => nameof(CreateWorkspace);
}
