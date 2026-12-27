using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Maps;

public interface IMapRepository
{
    ValueTask<PublishedMapTargets> PublishedTargetsAsync(Guid siteId, Guid spaceId, CancellationToken token);
    ValueTask<IReadOnlyList<MapDocument>> DocumentsAsync(Guid? siteId, CancellationToken token);
    ValueTask<MapDocument?> FindDocumentAsync(Guid id, CancellationToken token);
    ValueTask<MapRevision?> FindRevisionAsync(Guid id, CancellationToken token);
    ValueTask<IReadOnlyList<MapRevision>> RevisionsAsync(Guid documentId, CancellationToken token);
    ValueTask<IReadOnlyList<MapShape>> ShapesAsync(Guid revisionId, CancellationToken token);
    ValueTask<HashSet<Guid>> ShapeIdsAsync(Guid documentId, CancellationToken token);
    ValueTask<Dictionary<Guid, MapVerificationRecord>> EvidenceAsync(Guid[] ids, CancellationToken token);
    ValueTask<Dictionary<Guid, Danka.NET.Domain.Dates.VerificationStatus>> SiteChecksAsync(Guid siteId, CancellationToken token);
    ValueTask<MapVerificationRecord?> FindVerificationAsync(Guid id, CancellationToken token);
    ValueTask<AssetDescriptor?> FindAssetAsync(Guid id, CancellationToken token);
    ValueTask<VisitorBackgroundApproval?> FindApprovalAsync(Guid id, CancellationToken token);
    void Add(MapDocument value);
    void Add(MapRevision value);
    void Add(MapShape value);
    void Add(MapVerificationRecord value);
    void Add(AssetDescriptor value);
    void Add(VisitorBackgroundApproval value);
    void Update(MapDocument value);
    void Update(MapRevision value);
    void Remove(MapShape value);
    void Remove(MapFacility value);
    // Release the partial unique Published index inside the same transaction before publishing its successor.
    ValueTask SupersedeAsync(MapRevision value, CancellationToken token);
}
