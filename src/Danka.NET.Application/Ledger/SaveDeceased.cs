using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record SaveDeceased(Guid OperationId, Guid DeceasedId, long ExpectedRevision, DeceasedInput Input, bool RecordNameHistory = false) : ICommand<LedgerSaveResult>
{
    public IReadOnlyList<HouseholdRelationInput> Households { get; init; } = [];
    public IReadOnlyList<RelatedPersonInput> RelatedPeople { get; init; } = [];
    public override string ToString() => nameof(SaveDeceased);
}
