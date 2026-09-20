using Zendiator;
namespace Danka.NET.Application.Burial;
public sealed record GetLocations(Guid SiteId) : IQuery<IReadOnlyList<LocationDetails>>
{
    public override string ToString() => nameof(GetLocations);
}
