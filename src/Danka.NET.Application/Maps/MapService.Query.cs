using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Maps;

public sealed partial class MapService
{
    public ValueTask<PublishedMapTargets> PublishedTargetsAsync(Guid spaceId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Permission.Read, async (transaction, token) =>
        {
            if (spaceId == Guid.Empty) throw Invalid();
            var space = await transaction.Burials.FindSpaceAsync(spaceId, token).ConfigureAwait(false);
            if (space is null || space.IsDeleted) throw new UseCaseException("BURIAL_SPACE_NOT_FOUND", "区画が見つかりません。");
            return await transaction.Maps.PublishedTargetsAsync(space.BurialSiteId, spaceId, token).ConfigureAwait(false);
        }, cancellationToken);

    public ValueTask<MapDocumentDetails?> DocumentAsync(Guid documentId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync<MapDocumentDetails?>(Permission.Read, async (transaction, token) =>
        {
            var document = await transaction.Maps.FindDocumentAsync(documentId, token).ConfigureAwait(false);
            if (document is null) return null;
            var versions = await transaction.Maps.RevisionsAsync(document.Id, token).ConfigureAwait(false);
            return new(document.Id, document.Revision, document.BurialSiteId, document.InternalNameRaw, document.PublishedRevisionId,
                versions.Select(value => new MapRevisionSummary(value.Id, value.Revision, value.Version, value.Status)).ToArray());
        }, cancellationToken);

    public ValueTask<IReadOnlyList<MapDocumentDetails>> MapsAsync(Guid? burialSiteId = null, CancellationToken cancellationToken = default) =>
        executor.ReadAsync<IReadOnlyList<MapDocumentDetails>>(Permission.Read, async (transaction, token) =>
        {
            if (burialSiteId == Guid.Empty) throw Invalid();
            var results = new List<MapDocumentDetails>();
            foreach (var document in await transaction.Maps.DocumentsAsync(burialSiteId, token).ConfigureAwait(false))
            {
                var versions = await transaction.Maps.RevisionsAsync(document.Id, token).ConfigureAwait(false);
                results.Add(new(document.Id, document.Revision, document.BurialSiteId, document.InternalNameRaw, document.PublishedRevisionId,
                    versions.Select(value => new MapRevisionSummary(value.Id, value.Revision, value.Version, value.Status)).ToArray()));
            }
            return results;
        }, cancellationToken);

    public ValueTask<MapRevisionDetails?> RevisionAsync(Guid revisionId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync<MapRevisionDetails?>(Permission.Read, async (transaction, token) =>
        {
            if (revisionId == Guid.Empty) throw Invalid();
            var revision = await transaction.Maps.FindRevisionAsync(revisionId, token).ConfigureAwait(false);
            if (revision is null) return null;
            var approval = revision.VisitorBackgroundApprovalId is { } id
                ? await transaction.Maps.FindApprovalAsync(id, token).ConfigureAwait(false) : null;
            return new(revision.Id, revision.Revision, revision.MapDocumentId, revision.Version, revision.BaseRevisionId, revision.Status,
                ToContent(revision, await transaction.Maps.ShapesAsync(revision.Id, token).ConfigureAwait(false)), revision.ContentDigest,
                approval is { Status: ApprovalStatus.Approved } ? approval.Revision : null);
        }, cancellationToken);

    public ValueTask<IReadOnlyList<MapDiagnostic>> DiagnosticsAsync(Guid revisionId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync<IReadOnlyList<MapDiagnostic>>(Permission.Read, async (transaction, token) =>
        {
            if (revisionId == Guid.Empty) throw Invalid();
            var revision = await transaction.Maps.FindRevisionAsync(revisionId, token).ConfigureAwait(false) ?? throw new UseCaseException("MAP_REVISION_NOT_FOUND", "地図版が見つかりません。");
            var document = await transaction.Maps.FindDocumentAsync(revision.MapDocumentId, token).ConfigureAwait(false) ?? throw Invalid();
            var shapes = await transaction.Maps.ShapesAsync(revision.Id, token).ConfigureAwait(false);
            var content = ToContent(revision, shapes);
            var results = new List<MapDiagnostic>();
            AssetDescriptor? internalAsset = null;
            if (revision.InternalBackgroundAssetId is { } internalId)
            {
                internalAsset = await transaction.Maps.FindAssetAsync(internalId, token).ConfigureAwait(false);
                if (internalAsset is null || !await IsAssetHealthyAsync(internalAsset, token).ConfigureAwait(false)) results.Add(new("MissingOrCorruptAsset", "内部背景素材を確認できません。"));
            }
            if (revision.VisitorBackgroundAssetId is { } visitorId)
            {
                var visitorAsset = await transaction.Maps.FindAssetAsync(visitorId, token).ConfigureAwait(false);
                if (visitorAsset is null || !await IsAssetHealthyAsync(visitorAsset, token).ConfigureAwait(false)) results.Add(new("MissingOrCorruptAsset", "来訪者用背景素材を確認できません。"));
            }

            var linked = new HashSet<Guid>();
            foreach (var shape in shapes)
            {
                if (shape.BurialSpaceId is not { } spaceId) { results.Add(new("UnlinkedShape", "紐付け先がない図形です。", shape.ShapeId)); continue; }
                linked.Add(spaceId);
                var space = await transaction.Burials.FindSpaceAsync(spaceId, token).ConfigureAwait(false);
                if (space is null || space.IsDeleted || space.BurialSiteId != document.BurialSiteId) { results.Add(new("NeedsReview", "紐付け先の区画を確認してください。", shape.ShapeId, spaceId)); continue; }
                if (space.CheckStatus != VerificationStatus.Confirmed)
                    results.Add(new("SpaceLocationUnconfirmed", "区画の所在確認が必要です。", shape.ShapeId, spaceId));
                var digest = MapContentDigest.Evidence(content, content.Shapes.Single(value => value.ShapeId == shape.ShapeId), internalAsset);
                if (shape.VerificationRecordId is not { } recordId || await transaction.Maps.FindVerificationAsync(recordId, token).ConfigureAwait(false) is not { Result: VerificationStatus.Confirmed } record ||
                    record.MapDocumentId != document.Id || record.ShapeId != shape.ShapeId || record.BurialSpaceId != spaceId || record.ContentDigest != digest)
                    results.Add(new("NeedsReview", "図形の照合が必要です。", shape.ShapeId, spaceId));
            }
            for (var skip = 0; ; skip += 100)
            {
                var spaces = await transaction.Burials.SpacesAsync(document.BurialSiteId, null, "", false, skip, 100, token).ConfigureAwait(false);
                foreach (var space in spaces.Where(value => !linked.Contains(value.Id)))
                {
                    results.Add(new("SpaceWithoutShape", "地図図形がない区画です。", null, space.Id));
                    if (space.CheckStatus != VerificationStatus.Confirmed)
                        results.Add(new("SpaceLocationUnconfirmed", "区画の所在確認が必要です。", null, space.Id));
                }
                if (spaces.Count < 100) break;
            }
            return results;
        }, cancellationToken);

    private async ValueTask<bool> IsAssetHealthyAsync(AssetDescriptor asset, CancellationToken token)
    {
        try { await VerifyAssetAsync(asset, token).ConfigureAwait(false); return true; }
        catch (OperationCanceledException) { throw; }
        catch (UseCaseException) { return false; }
    }
}
