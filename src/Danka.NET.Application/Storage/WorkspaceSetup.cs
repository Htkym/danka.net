namespace Danka.NET.Application.Storage;

public sealed record WorkspaceSetup(string TempleNameRaw, bool IsDemo, string AdministratorLogin,
    string AdministratorDisplayName, string AdministratorPassword)
{
    public override string ToString() => nameof(WorkspaceSetup);
}
