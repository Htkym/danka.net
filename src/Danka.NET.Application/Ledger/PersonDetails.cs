using Danka.NET.Domain.Dates;

namespace Danka.NET.Application.Ledger;

public sealed record LinkedDeath(Guid Id, HistoricalDate DeathDate);

public sealed record PersonDetails(Guid Id, long Revision, PersonInput Input, IReadOnlyList<SearchAliasInput> Aliases,
    IReadOnlyList<HouseholdRelationInput> Households, bool IsDeleted)
{
    public LinkedDeath? Death { get; init; }
    public bool HasDeathRecord { get; init; }
    public IReadOnlyList<DharmaNameVersion> DharmaNames { get; init; } = [];
    public override string ToString() => nameof(PersonDetails);
}
