namespace Danka.NET.Application.Ledger;

public sealed record PersonDetails(Guid Id, long Revision, PersonInput Input, IReadOnlyList<SearchAliasInput> Aliases,
    IReadOnlyList<HouseholdRelationInput> Households, bool IsDeleted)
{
    public override string ToString() => nameof(PersonDetails);
}
