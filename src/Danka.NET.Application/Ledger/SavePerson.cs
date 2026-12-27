using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record SavePerson(Guid OperationId, Guid PersonId, long ExpectedRevision, PersonInput Input, string? Reason = null) : ICommand<LedgerSaveResult>
{
    public IReadOnlyList<SearchAliasInput> Aliases { get; init; } = [];
    public IReadOnlyList<HouseholdRelationInput> Households { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingNameChange? LivingName { get; init; }
    public override string ToString() => nameof(SavePerson);
}
