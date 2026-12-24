using Zendiator;

namespace Danka.NET.Application.Maps;

[Handler]
public sealed class GetMapDiagnosticsHandler(MapService service) : IQueryHandler<GetMapDiagnostics, IReadOnlyList<MapDiagnostic>>
{
    public ValueTask<IReadOnlyList<MapDiagnostic>> HandleAsync(GetMapDiagnostics request, CancellationToken cancellationToken) => service.DiagnosticsAsync(request.RevisionId, cancellationToken);
}
