namespace Danka.NET.Infrastructure.Storage;

public sealed record CreatedWorkspace(WorkspaceHandle Workspace, string RecoveryCode, bool RecoveryCodeAcknowledged = false)
{
    public override string ToString() => nameof(CreatedWorkspace);
}
