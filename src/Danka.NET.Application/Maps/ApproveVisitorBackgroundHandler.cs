using Zendiator;

namespace Danka.NET.Application.Maps;

[Handler]
public sealed class ApproveVisitorBackgroundHandler(MapService service) : ICommandHandler<ApproveVisitorBackground, MapSaveResult>
{
    public ValueTask<MapSaveResult> HandleAsync(ApproveVisitorBackground request, CancellationToken cancellationToken) => service.ApproveVisitorBackgroundAsync(request, cancellationToken);
}
