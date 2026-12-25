using Zendiator;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class GetBurialSitesHandler(BurialService service) : IQueryHandler<GetBurialSites, IReadOnlyList<BurialSiteDetails>>
{
    public ValueTask<IReadOnlyList<BurialSiteDetails>> HandleAsync(GetBurialSites request, CancellationToken cancellationToken) => service.SitesAsync(cancellationToken);
}
