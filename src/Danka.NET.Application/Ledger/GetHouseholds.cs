using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record GetHouseholds(string? Search = null, Guid? DistrictId = null, Guid? CategoryId = null,
    bool Deleted = false, int Skip = 0, int Take = 100) : IQuery<IReadOnlyList<HouseholdDetails>>
{
    public override string ToString() => nameof(GetHouseholds);
}
