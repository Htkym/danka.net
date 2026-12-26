using Danka.NET.Application.Maps;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteMapRepository(DankaDbContext db) : IMapRepository
{
    public async ValueTask<PublishedMapTargets> PublishedTargetsAsync(Guid siteId, Guid spaceId, CancellationToken token)
    {
        var links = from shape in db.Set<MapShape>()
                    join revision in db.Set<MapRevision>() on shape.MapRevisionId equals revision.Id
                    join document in db.Set<MapDocument>() on revision.MapDocumentId equals document.Id
                    where shape.BurialSpaceId == spaceId && document.BurialSiteId == siteId && document.Status == MapDocumentStatus.Active
                    select new { shape, revision, document };
        var targets = await links.Where(value => value.revision.Status == MapRevisionStatus.Published && value.document.PublishedRevisionId == value.revision.Id)
            .OrderBy(value => value.document.InternalNameRaw).ThenBy(value => value.document.Id)
            .Select(value => new PublishedMapTarget(value.document.Id, value.document.InternalNameRaw, value.revision.Id, value.shape.ShapeId))
            .ToArrayAsync(token).ConfigureAwait(false);
        if (targets.Length != 0) return new(PublishedMapTargetState.Found, targets);
        return new(await links.AnyAsync(token).ConfigureAwait(false) ? PublishedMapTargetState.NoPublishedMap : PublishedMapTargetState.MapNotRegistered, targets);
    }

    public async ValueTask<IReadOnlyList<MapDocument>> DocumentsAsync(Guid? siteId, CancellationToken token) =>
        await db.Set<MapDocument>().Where(value => value.Status == MapDocumentStatus.Active && (siteId == null || value.BurialSiteId == siteId))
            .OrderBy(value => value.InternalNameRaw).ThenBy(value => value.Id).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<MapDocument?> FindDocumentAsync(Guid id, CancellationToken token) => await db.Set<MapDocument>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<MapRevision?> FindRevisionAsync(Guid id, CancellationToken token) =>
        await db.Set<MapRevision>().Include(value => value.Facilities).SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<MapRevision>> RevisionsAsync(Guid documentId, CancellationToken token) =>
        await db.Set<MapRevision>().Where(value => value.MapDocumentId == documentId).OrderByDescending(value => value.Version).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<IReadOnlyList<MapShape>> ShapesAsync(Guid revisionId, CancellationToken token) =>
        await db.Set<MapShape>().Where(value => value.MapRevisionId == revisionId).OrderBy(value => value.DisplayOrder).ThenBy(value => value.ShapeId).ToArrayAsync(token).ConfigureAwait(false);
    public async ValueTask<HashSet<Guid>> ShapeIdsAsync(Guid documentId, CancellationToken token) =>
        await (from shape in db.Set<MapShape>() join revision in db.Set<MapRevision>() on shape.MapRevisionId equals revision.Id
               where revision.MapDocumentId == documentId select shape.ShapeId).Distinct().ToHashSetAsync(token).ConfigureAwait(false);

    public async ValueTask<Dictionary<Guid, MapVerificationRecord>> EvidenceAsync(Guid[] ids, CancellationToken token) =>
        ids.Length == 0 ? [] : await db.Set<MapVerificationRecord>().AsNoTracking().Where(e => ids.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, token).ConfigureAwait(false);

    public async ValueTask<Dictionary<Guid, Danka.NET.Domain.Dates.VerificationStatus>> SiteChecksAsync(Guid siteId, CancellationToken token) =>
        await db.Set<BurialSpace>().Where(space => space.BurialSiteId == siteId && !space.IsDeleted)
            .Select(space => new { space.Id, space.CheckStatus }).ToDictionaryAsync(space => space.Id, space => space.CheckStatus, token).ConfigureAwait(false);

    public async ValueTask<MapVerificationRecord?> FindVerificationAsync(Guid id, CancellationToken token) => await db.Set<MapVerificationRecord>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<AssetDescriptor?> FindAssetAsync(Guid id, CancellationToken token) => await db.Set<AssetDescriptor>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public async ValueTask<VisitorBackgroundApproval?> FindApprovalAsync(Guid id, CancellationToken token) => await db.Set<VisitorBackgroundApproval>().SingleOrDefaultAsync(value => value.Id == id, token).ConfigureAwait(false);
    public void Add(MapDocument value) => db.Add(value);
    public void Add(MapRevision value) => db.Add(value);
    public void Add(MapShape value) => db.Add(value);
    public void Add(MapVerificationRecord value) => db.Add(value);
    public void Add(AssetDescriptor value) => db.Add(value);
    public void Add(VisitorBackgroundApproval value) => db.Add(value);
    public void Update(MapDocument value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
    public void Update(MapRevision value) => db.Entry(value).Property(row => row.Revision).IsModified = true;
    public void Remove(MapShape value) => db.Remove(value);
    public void Remove(MapFacility value) => db.Remove(value);
    public async ValueTask SupersedeAsync(MapRevision value, CancellationToken token)
    {
        if (value.Status != MapRevisionStatus.Published) throw new InvalidOperationException("Only the current published revision may be superseded.");
        value.Status = MapRevisionStatus.Superseded;
        await db.SaveChangesAsync(token).ConfigureAwait(false);
    }
}
