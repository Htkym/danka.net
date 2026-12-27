using Zendiator;

namespace Danka.NET.Application.Burial;

public sealed record BurialCatalog(IReadOnlyList<BurialSiteDetails> Sites, IReadOnlyList<LocationDetails> Locations, IReadOnlyList<BurialSpaceListRow> Spaces)
{
    public long ContentChangeSequence { get; init; }
    public override string ToString() => nameof(BurialCatalog);
}

public sealed record GetBurialCatalog(Guid? SiteId = null, string? Search = null, bool Deleted = false) : IQuery<BurialCatalog>
{
    public override string ToString() => nameof(GetBurialCatalog);
}

[Handler]
public sealed class GetBurialCatalogHandler(BurialService service) : IQueryHandler<GetBurialCatalog, BurialCatalog>
{
    public ValueTask<BurialCatalog> HandleAsync(GetBurialCatalog request, CancellationToken cancellationToken) =>
        service.CatalogAsync(request.SiteId, request.Search, request.Deleted, cancellationToken);
}
