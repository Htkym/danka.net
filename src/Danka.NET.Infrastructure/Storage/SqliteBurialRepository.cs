using Danka.NET.Application.Burial;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteBurialRepository(DankaDbContext db) : IBurialRepository
{
    public async ValueTask<BurialSite?> FindSiteAsync(Guid id, CancellationToken token) => await db.Set<BurialSite>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<LocationNode?> FindLocationAsync(Guid id, CancellationToken token) => await db.Set<LocationNode>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<BurialSpace?> FindSpaceAsync(Guid id, CancellationToken token) => await db.Set<BurialSpace>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<BurialRight?> FindRightAsync(Guid id, CancellationToken token) => await db.Set<BurialRight>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<IntermentRecord?> FindIntermentAsync(Guid id, CancellationToken token) => await db.Set<IntermentRecord>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<BurialSite>> SitesAsync(CancellationToken token) => await db.Set<BurialSite>().AsNoTracking().OrderBy(value => value.NameRaw).ThenBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<LocationNode>> LocationsAsync(Guid siteId, CancellationToken token) => await db.Set<LocationNode>().AsNoTracking().Where(value => value.BurialSiteId == siteId).OrderBy(value => value.SortOrder).ThenBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<BurialSpace>> SpacesAsync(Guid? siteId, Guid? locationId, string key, bool deleted, int skip, int take, CancellationToken token) =>
        await db.Set<BurialSpace>().AsNoTracking().Where(value => value.IsDeleted == deleted && (siteId == null || value.BurialSiteId == siteId) &&
            (locationId == null || value.NumberingScopeNodeId == locationId) && (key == "" || value.CodeKey.Contains(key)))
            .OrderBy(value => value.CodeKey).ThenBy(value => value.Id).Skip(skip).Take(take).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<BurialRight>> RightsAsync(Guid spaceId, CancellationToken token) => await db.Set<BurialRight>().Where(value => value.BurialSpaceId == spaceId).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<IntermentRecord>> IntermentsAsync(Guid spaceId, CancellationToken token) => await db.Set<IntermentRecord>().Where(value => value.BurialSpaceId == spaceId).OrderBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<bool> HasCurrentIntermentAsync(Guid deceasedId, Guid? exceptId, CancellationToken token) => await db.Set<IntermentRecord>().AnyAsync(value => value.DeceasedRecordId == deceasedId && value.Id != exceptId && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false);
    public async ValueTask<bool> HasOccupantsAsync(Guid spaceId, CancellationToken token) =>
        await db.Set<BurialRight>().AnyAsync(value => value.BurialSpaceId == spaceId && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false) ||
        await db.Set<IntermentRecord>().AnyAsync(value => value.BurialSpaceId == spaceId && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false);
    public async ValueTask<bool> HasMapLinksAsync(Guid spaceId, CancellationToken token) => await db.Set<MapShape>().AnyAsync(value => value.BurialSpaceId == spaceId, token).ConfigureAwait(false);
    public void Add(BurialSite value) => db.Add(value);
    public void Add(LocationNode value) => db.Add(value);
    public void Add(BurialSpace value) => db.Add(value);
    public void Add(BurialRight value) => db.Add(value);
    public void Add(IntermentRecord value) => db.Add(value);
    public void Update(BurialSite value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
    public void Update(LocationNode value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
    public void Update(BurialSpace value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
}
