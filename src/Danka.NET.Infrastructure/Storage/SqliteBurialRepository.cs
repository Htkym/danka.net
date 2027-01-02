using Danka.NET.Application.Burial;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed partial class SqliteBurialRepository(DankaDbContext db) : IBurialRepository
{
    public async ValueTask<BurialSite?> FindSiteAsync(Guid id, CancellationToken token) => await db.Set<BurialSite>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<LocationNode?> FindLocationAsync(Guid id, CancellationToken token) => await db.Set<LocationNode>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<BurialSpace?> FindSpaceAsync(Guid id, CancellationToken token) => await db.Set<BurialSpace>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<bool> HasSpaceCodesAsync(Guid scopeId, string[] keys, CancellationToken token) =>
        await db.Set<BurialSpace>().AnyAsync(row => row.NumberingScopeNodeId == scopeId && keys.Contains(row.CodeKey), token).ConfigureAwait(false);
    public async ValueTask<MemorialTabletRecord?> FindTabletAsync(Guid id, CancellationToken token) =>
        await db.Set<MemorialTabletRecord>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<MemorialTabletRecord>> TabletsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token) =>
        await db.Set<MemorialTabletRecord>().Where(value => ids.Contains(value.BurialSpaceId) && !value.IsDeleted).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<BurialRight?> FindRightAsync(Guid id, CancellationToken token) => await db.Set<BurialRight>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<IntermentRecord?> FindIntermentAsync(Guid id, CancellationToken token) => await db.Set<IntermentRecord>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<BurialSiteDetails>> SitesAsync(CancellationToken token) =>
        await (from site in db.Set<BurialSite>()
               join root in db.Set<LocationNode>().Where(n => n.Kind == LocationKind.Root) on site.Id equals root.BurialSiteId into roots
               from root in roots.DefaultIfEmpty()
               orderby site.NameRaw, site.Id
               select new BurialSiteDetails(site.Id, site.Revision, new BurialSiteInput(site.NameRaw, site.Kind, site.NoteRaw), root.Id))
            .ToArrayAsync(token).ConfigureAwait(false);

    public async ValueTask<IReadOnlyList<LocationNode>> LocationsAsync(Guid siteId, CancellationToken token) => await db.Set<LocationNode>().AsNoTracking().Where(value => value.BurialSiteId == siteId).OrderBy(value => value.SortOrder).ThenBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<BurialRight>> RightsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token) => await db.Set<BurialRight>().Where(value => ids.Contains(value.BurialSpaceId)).OrderByDescending(value => value.CreatedAtUtc).ThenBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<IntermentRecord>> IntermentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token) => await db.Set<IntermentRecord>().Where(value => ids.Contains(value.BurialSpaceId)).OrderByDescending(value => value.CreatedAtUtc).ThenBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<IntermentHistoryItem>> HistoryAsync(Guid deceasedId, CancellationToken token) =>
        await (from item in db.Set<IntermentRecord>().AsNoTracking()
               join space in db.Set<BurialSpace>() on item.BurialSpaceId equals space.Id
               join site in db.Set<BurialSite>() on space.BurialSiteId equals site.Id
               where item.DeceasedRecordId == deceasedId
               orderby item.CreatedAtUtc, item.Id
               select new IntermentHistoryItem(item.Id, item.PredecessorId, item.CorrectsRecordId, site.NameRaw, space.Id,
                   space.CodeRaw, space.IsDeleted, item.EntryKind, item.IntermentKind, item.Status, item.IntermentDate, item.EndedOn))
            .ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<bool> HasCurrentIntermentAsync(Guid deceasedId, Guid? exceptId, CancellationToken token, Guid? spaceId = null) => await db.Set<IntermentRecord>().AnyAsync(value => value.DeceasedRecordId == deceasedId && (spaceId == null || value.BurialSpaceId == spaceId) && value.Id != exceptId && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false);
    public async ValueTask<bool> HasOccupantsAsync(Guid spaceId, CancellationToken token, Guid? exceptRightId = null) =>
        await db.Set<MemorialTabletRecord>().AnyAsync(value => value.BurialSpaceId == spaceId && !value.IsDeleted, token).ConfigureAwait(false) ||
        await db.Set<BurialRight>().AnyAsync(value => value.BurialSpaceId == spaceId && value.Id != exceptRightId && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false) ||
        await db.Set<IntermentRecord>().AnyAsync(value => value.BurialSpaceId == spaceId && value.Status == CurrentRecordStatus.Current, token).ConfigureAwait(false);
    public async ValueTask<bool> HasMapLinksAsync(Guid spaceId, CancellationToken token) => await db.Set<MapShape>().AnyAsync(value => value.BurialSpaceId == spaceId, token).ConfigureAwait(false);
    public void Add(BurialSite value) => db.Add(value);
    public void Add(LocationNode value) => db.Add(value);
    public void Add(BurialSpace value) => db.Add(value);
    public void Add(BurialRight value) => db.Add(value);
    public void Add(MemorialTabletRecord value) => db.Add(value);
    public void Update(MemorialTabletRecord value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
    public void Add(IntermentRecord value) => db.Add(value);
    public void Update(BurialSite value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
    public void Update(LocationNode value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
    public void Update(BurialSpace value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
}
