namespace Danka.NET.Application.Ledger;

public sealed record HouseholdRelationInput(Guid Id, Guid HouseholdId, string? RelationshipRaw = null, string? NoteRaw = null)
{
    public override string ToString() => nameof(HouseholdRelationInput);
}
