using Danka.NET.Domain.Dates;

namespace Danka.NET.Application.Ledger;

public sealed record DeceasedDetails(Guid Id, long Revision, DeceasedInput Input, IReadOnlyList<HouseholdRelationInput> Households,
    IReadOnlyList<RelatedPersonInput> RelatedPeople, HistoricalDate? BirthDate, bool IsDeleted)
{
    public IReadOnlyList<DharmaNameVersion> DharmaNames { get; init; } = [];
    public override string ToString() => nameof(DeceasedDetails);
}
