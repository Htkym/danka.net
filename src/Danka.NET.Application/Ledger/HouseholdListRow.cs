using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record HouseholdListRow(Guid Id, bool IsDeleted, string DisplayNameRaw, string? ReadingRaw, string? PhoneRaw, string? AddressRaw, Guid? DistrictId, Guid? CategoryId, string? RepresentativeName, string? HouseholdCode = null)
{
    public override string ToString() => nameof(HouseholdListRow);
}

public sealed record GetHouseholdList(string? Search = null, Guid? DistrictId = null, Guid? CategoryId = null, bool Deleted = false, int? Take = null) : IQuery<IReadOnlyList<HouseholdListRow>>
{
    public override string ToString() => nameof(GetHouseholdList);
}

[Handler]
public sealed class GetHouseholdListHandler(HouseholdService service) : IQueryHandler<GetHouseholdList, IReadOnlyList<HouseholdListRow>>
{
    public ValueTask<IReadOnlyList<HouseholdListRow>> HandleAsync(GetHouseholdList request, CancellationToken cancellationToken) =>
        service.ListAsync(request.Search, request.DistrictId, request.CategoryId, request.Deleted, request.Take, cancellationToken);
}
