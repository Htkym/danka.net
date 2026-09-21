using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed record RestoreWorkspace(string Directory, WorkspaceRestoreSetup Setup) : ICommand<WorkspaceCreationResult>
{
    public override string ToString() => nameof(RestoreWorkspace);
}
