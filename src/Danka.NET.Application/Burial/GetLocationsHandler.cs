using Zendiator;
namespace Danka.NET.Application.Burial;
public sealed class GetLocationsHandler(BurialService service) : IQueryHandler<GetLocations, IReadOnlyList<LocationDetails>>
{
    public ValueTask<IReadOnlyList<LocationDetails>> HandleAsync(GetLocations request, CancellationToken cancellationToken) => service.LocationsAsync(request.SiteId, cancellationToken);
}
