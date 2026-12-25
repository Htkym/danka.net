using Zendiator;
namespace Danka.NET.Application.Maps;
[Handler]
public sealed class GetMapDocumentHandler(MapService service) : IQueryHandler<GetMapDocument, MapDocumentDetails?>
{
    public ValueTask<MapDocumentDetails?> HandleAsync(GetMapDocument request, CancellationToken cancellationToken) => service.DocumentAsync(request.Id, cancellationToken);
}
