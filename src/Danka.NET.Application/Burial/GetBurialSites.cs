using Zendiator;
namespace Danka.NET.Application.Burial;
public sealed record GetBurialSites() : IQuery<IReadOnlyList<BurialSiteDetails>>
{
    public override string ToString() => nameof(GetBurialSites);
}
