using Zendiator;

namespace Danka.NET.Application.Maps;

public sealed class GetMapsHandler(MapService service) : IQueryHandler<GetMaps, IReadOnlyList<MapDocumentDetails>>
{
    public ValueTask<IReadOnlyList<MapDocumentDetails>> HandleAsync(GetMaps request, CancellationToken cancellationToken) => service.MapsAsync(request.BurialSiteId, cancellationToken);
}
