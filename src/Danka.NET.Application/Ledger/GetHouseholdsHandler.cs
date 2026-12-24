using Zendiator;

namespace Danka.NET.Application.Ledger;

[Handler]
public sealed class GetHouseholdsHandler(HouseholdService households) : IQueryHandler<GetHouseholds, IReadOnlyList<HouseholdDetails>>
{
    public ValueTask<IReadOnlyList<HouseholdDetails>> HandleAsync(GetHouseholds request, CancellationToken cancellationToken) =>
        households.SearchAsync(request.Search, request.DistrictId, request.CategoryId, request.Deleted, request.Skip, request.Take, cancellationToken);
}
