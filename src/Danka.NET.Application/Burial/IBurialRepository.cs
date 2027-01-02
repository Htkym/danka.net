using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Burial;
public interface IBurialRepository
{
    ValueTask<BurialCatalog> CatalogAsync(Guid? siteId, string key, bool deleted, CancellationToken token);
    ValueTask<IReadOnlyList<BurialSpaceListRow>> ListBurialSpaceAsync(Guid? siteId, Guid? locationId, string key, bool deleted, Guid? householdId, int? take, bool intermentOnly, CancellationToken token);
    ValueTask<BurialSite?> FindSiteAsync(Guid id, CancellationToken token);
    ValueTask<LocationNode?> FindLocationAsync(Guid id, CancellationToken token);
    ValueTask<BurialSpace?> FindSpaceAsync(Guid id, CancellationToken token);
    ValueTask<bool> HasSpaceCodesAsync(Guid scopeId, string[] keys, CancellationToken token);
    ValueTask<MemorialTabletRecord?> FindTabletAsync(Guid id, CancellationToken token);
    ValueTask<IReadOnlyList<MemorialTabletRecord>> TabletsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token);
    ValueTask<BurialRight?> FindRightAsync(Guid id, CancellationToken token);
    ValueTask<IntermentRecord?> FindIntermentAsync(Guid id, CancellationToken token);
    ValueTask<IReadOnlyList<BurialSiteDetails>> SitesAsync(CancellationToken token);
    ValueTask<IReadOnlyList<LocationNode>> LocationsAsync(Guid siteId, CancellationToken token);
    ValueTask<IReadOnlyList<BurialSpace>> SpacesAsync(Guid? siteId, Guid? locationId, string key, bool deleted, int skip, int take, CancellationToken token, Guid? householdId = null);
    ValueTask<IReadOnlyList<BurialRight>> RightsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token);
    ValueTask<IReadOnlyList<IntermentRecord>> IntermentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token);
    ValueTask<IReadOnlyList<IntermentHistoryItem>> HistoryAsync(Guid deceasedId, CancellationToken token);
    ValueTask<bool> HasCurrentIntermentAsync(Guid deceasedId, Guid? exceptId, CancellationToken token, Guid? spaceId = null);
    ValueTask<bool> HasOccupantsAsync(Guid spaceId, CancellationToken token, Guid? exceptRightId = null);
    ValueTask<bool> HasMapLinksAsync(Guid spaceId, CancellationToken token);
    void Add(BurialSite value);
    void Add(LocationNode value);
    void Add(BurialSpace value);
    void Add(BurialRight value);
    void Add(MemorialTabletRecord value);
    void Update(MemorialTabletRecord value);
    void Add(IntermentRecord value);
    void Update(BurialSite value);
    void Update(LocationNode value);
    void Update(BurialSpace value);
}
