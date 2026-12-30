using Danka.NET.Domain.Dates;
using Zendiator;

namespace Danka.NET.Application.Genealogy;

public sealed record NewRelative(Guid Id, Guid HouseholdId, string Name, string? Reading, string? DharmaName,
    string? DharmaReading, HistoricalDate? DeathDate, string? Relationship)
{
    public override string ToString() => nameof(NewRelative);
}

public sealed record KinshipChange(Guid Id, long ExpectedRevision, KinshipLinkInput Input, bool Deleted = false);

public sealed record SaveKinship(Guid OperationId, long ExpectedContentSequence, IReadOnlyList<KinshipChange> Changes,
    string Reason, NewRelative? Relative = null) : ICommand<long>
{
    public override string ToString() => nameof(SaveKinship);
}

[Handler]
public sealed class SaveKinshipHandler(GenealogyService service) : ICommandHandler<SaveKinship, long>
{
    public ValueTask<long> HandleAsync(SaveKinship request, CancellationToken cancellationToken) =>
        service.SaveAsync(request, cancellationToken);
}
