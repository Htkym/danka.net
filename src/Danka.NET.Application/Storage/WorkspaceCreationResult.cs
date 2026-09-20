namespace Danka.NET.Application.Storage;

public sealed record WorkspaceCreationResult(string RecoveryCode)
{
    public override string ToString() => nameof(WorkspaceCreationResult);
}
