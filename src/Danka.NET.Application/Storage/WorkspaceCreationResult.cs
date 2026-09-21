namespace Danka.NET.Application.Storage;

public sealed record WorkspaceCreationResult(string RecoveryCode, bool RecoveryCodeAcknowledged = false)
{
    public override string ToString() => nameof(WorkspaceCreationResult);
}
