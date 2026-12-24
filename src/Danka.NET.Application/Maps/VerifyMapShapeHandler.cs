using Zendiator;

namespace Danka.NET.Application.Maps;

[Handler]
public sealed class VerifyMapShapeHandler(MapService service) : ICommandHandler<VerifyMapShape, MapSaveResult>
{
    public ValueTask<MapSaveResult> HandleAsync(VerifyMapShape request, CancellationToken cancellationToken) => service.VerifyShapeAsync(request, cancellationToken);
}
