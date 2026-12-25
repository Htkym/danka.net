using Zendiator;

namespace Danka.NET.Application.Maps;

[Handler]
public sealed class GetPublishedMapTargetsHandler(MapService service) : IQueryHandler<GetPublishedMapTargets, PublishedMapTargets>
{
    public ValueTask<PublishedMapTargets> HandleAsync(GetPublishedMapTargets request, CancellationToken cancellationToken) =>
        service.PublishedTargetsAsync(request.BurialSpaceId, cancellationToken);
}
