using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed record OpenWorkspace(string Directory) : ICommand
{
    public override string ToString() => nameof(OpenWorkspace);
}
