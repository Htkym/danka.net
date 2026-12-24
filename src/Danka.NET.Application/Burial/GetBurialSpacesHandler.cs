using Zendiator;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class GetBurialSpacesHandler(BurialService service) : IQueryHandler<GetBurialSpaces, IReadOnlyList<BurialSpaceDetails>>
{
    public ValueTask<IReadOnlyList<BurialSpaceDetails>> HandleAsync(GetBurialSpaces request, CancellationToken cancellationToken) => service.SearchAsync(request.SiteId, request.LocationId, request.Search, request.Deleted, request.Skip, request.Take, cancellationToken, request.HouseholdId);
}
