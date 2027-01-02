using Zendiator;

namespace Danka.NET.Application.Burial;

public sealed record BurialSpaceListRow(Guid Id, bool IsDeleted, BurialSpaceInput Input, string CurrentHolders)
{
    public override string ToString() => nameof(BurialSpaceListRow);
}

public sealed record GetBurialSpaceList(Guid? SiteId = null, Guid? LocationId = null, string? Search = null, bool Deleted = false, Guid? HouseholdId = null, int? Take = null, bool IntermentOnly = false) : IQuery<IReadOnlyList<BurialSpaceListRow>>
{
    public override string ToString() => nameof(GetBurialSpaceList);
}

[Handler]
public sealed class GetBurialSpaceListHandler(BurialService service) : IQueryHandler<GetBurialSpaceList, IReadOnlyList<BurialSpaceListRow>>
{
    public ValueTask<IReadOnlyList<BurialSpaceListRow>> HandleAsync(GetBurialSpaceList request, CancellationToken cancellationToken) =>
        service.ListAsync(request.SiteId, request.LocationId, request.Search, request.Deleted, request.HouseholdId, request.Take, request.IntermentOnly, cancellationToken);
}
