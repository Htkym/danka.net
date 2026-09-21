namespace Danka.NET.Application.Storage;

public sealed record WorkspaceRestoreSetup(string ArchivePath, string RecoveryCode, string AdministratorLogin,
    string AdministratorPassword, string Reason, bool ReplaceExisting = false,
    string? ExistingAdministratorLogin = null, string? ExistingAdministratorPassword = null)
{
    public override string ToString() => nameof(WorkspaceRestoreSetup);
}
