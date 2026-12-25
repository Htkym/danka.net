using Zendiator;

namespace Danka.NET.Application.Assets;

[Handler]
public sealed class GetMapImageHandler(MapImageService service) : IQueryHandler<GetMapImage, MapImageData>
{
    public ValueTask<MapImageData> HandleAsync(GetMapImage request, CancellationToken cancellationToken) => service.ReadAsync(request.AssetId, cancellationToken);
}
