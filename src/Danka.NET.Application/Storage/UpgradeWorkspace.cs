using Zendiator;
namespace Danka.NET.Application.Storage;
public sealed record UpgradeWorkspace(string Directory, string AdministratorLogin, string AdministratorPassword) : ICommand
{
    public override string ToString() => nameof(UpgradeWorkspace);
}
