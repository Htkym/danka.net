using Danka.NET.Domain.Dates;
using Zendiator;

namespace Danka.NET.Application.Maps;

public sealed record VerifyMapShapes(Guid OperationId, Guid RevisionId, long ExpectedRevision, IReadOnlyList<Guid> ShapeIds,
    VerificationStatus Result, string Reason) : ICommand<MapSaveResult>
{
    public override string ToString() => nameof(VerifyMapShapes);
}

[Handler]
public sealed class VerifyMapShapesHandler(MapService service) : ICommandHandler<VerifyMapShapes, MapSaveResult>
{
    public ValueTask<MapSaveResult> HandleAsync(VerifyMapShapes request, CancellationToken cancellationToken) =>
        service.VerifyShapesAsync(request, cancellationToken);
}
