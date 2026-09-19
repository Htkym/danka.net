namespace Danka.NET.Infrastructure.Storage;

public sealed record CreatedWorkspace(WorkspaceHandle Workspace, string RecoveryCode)
{
    public override string ToString() => nameof(CreatedWorkspace);
}
