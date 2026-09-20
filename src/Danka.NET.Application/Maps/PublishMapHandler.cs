using Zendiator;

namespace Danka.NET.Application.Maps;

public sealed class PublishMapHandler(MapService service) : ICommandHandler<PublishMap, MapSaveResult>
{
    public ValueTask<MapSaveResult> HandleAsync(PublishMap request, CancellationToken cancellationToken) => service.PublishAsync(request, cancellationToken);
}
