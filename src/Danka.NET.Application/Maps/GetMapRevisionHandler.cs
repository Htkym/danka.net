using Zendiator;

namespace Danka.NET.Application.Maps;

[Handler]
public sealed class GetMapRevisionHandler(MapService service) : IQueryHandler<GetMapRevision, MapRevisionDetails?>
{
    public ValueTask<MapRevisionDetails?> HandleAsync(GetMapRevision request, CancellationToken cancellationToken) => service.RevisionAsync(request.Id, cancellationToken);
}
