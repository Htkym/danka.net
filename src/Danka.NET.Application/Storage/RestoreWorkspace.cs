using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed record RestoreWorkspace(string Directory, WorkspaceRestoreSetup Setup,
    Func<string, CancellationToken, ValueTask<bool>>? ConfirmRecoveryCode = null) : ICommand<WorkspaceCreationResult>
{
    public override string ToString() => nameof(RestoreWorkspace);
}
