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

    public async ValueTask<IReadOnlyList<MapDiagnostic>> DiagnosticsAsync(Guid revisionId, CancellationToken cancellationToken = default)
    {
        var lease = session.Capture(Permission.Read);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lease.CancellationToken, cancellationToken);
        var backgrounds = new List<(AssetDescriptor? Image, string Message)>();
        var snapshot = await executor.ReadAsync(Permission.Read, async (transaction, token) =>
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
                backgrounds.Add((internalAsset, "内部背景素材を確認できません。"));
            }
            if (revision.VisitorBackgroundAssetId is { } visitorId)
            {
                var visitorAsset = await transaction.Maps.FindAssetAsync(visitorId, token).ConfigureAwait(false);
                backgrounds.Add((visitorAsset, "来訪者用背景素材を確認できません。"));
            }

            var checks = await transaction.Maps.SiteChecksAsync(document.BurialSiteId, token).ConfigureAwait(false);
            var evidenceById = await transaction.Maps.EvidenceAsync(shapes.Select(s => s.VerificationRecordId).OfType<Guid>().Distinct().ToArray(), token).ConfigureAwait(false);
            var linked = new HashSet<Guid>();
            foreach (var shape in content.Shapes)
            {
                if (shape.Role != MapShapeRole.Slot) continue;
                if (shape.BurialSpaceId is not { } spaceId) { results.Add(new("UnlinkedShape", "この図形には区画が設定されていません。", shape.ShapeId)); continue; }
                linked.Add(spaceId);
                if (!checks.TryGetValue(spaceId, out var status)) { results.Add(new("NeedsReview", "図形と結び付けた区画を確認してください。", shape.ShapeId, spaceId)); continue; }
                if (status != VerificationStatus.Confirmed)
                    results.Add(new("SpaceLocationUnconfirmed", "区画の所在確認が必要です。", shape.ShapeId, spaceId));
                var digest = MapContentDigest.Evidence(content, shape, internalAsset);
                if (shape.VerificationRecordId is not { } recordId || evidenceById.GetValueOrDefault(recordId) is not { Result: VerificationStatus.Confirmed } record ||
                    record.MapDocumentId != document.Id || record.ShapeId != shape.ShapeId || record.BurialSpaceId != spaceId || record.ContentDigest != digest)
                    results.Add(new("NeedsReview", "図形の照合が必要です。", shape.ShapeId, spaceId));
            }
            foreach (var (id, check) in checks.Where(entry => !linked.Contains(entry.Key)))
            {
                results.Add(new("SpaceWithoutShape", "地図図形がない区画です。", null, id));
                if (check != VerificationStatus.Confirmed)
                    results.Add(new("SpaceLocationUnconfirmed", "区画の所在確認が必要です。", null, id));
            }
            return (results, transaction.DatasetId, transaction.ContentChangeSequence);
        }, linked.Token).ConfigureAwait(false);
        if (backgrounds.Count == 0) return snapshot.results;
        var index = 0;
        foreach (var (image, message) in backgrounds)
        {
            linked.Token.ThrowIfCancellationRequested();
            if (image is null || !await IsAssetHealthyAsync(image, linked.Token).ConfigureAwait(false))
                snapshot.results.Insert(index++, new("MissingOrCorruptAsset", message));
        }
        session.EnsureCurrent(lease);
        return await executor.ReadAsync(Permission.Read, (transaction, _) =>
        {
            if (transaction.DatasetId != snapshot.DatasetId || transaction.ContentChangeSequence != snapshot.ContentChangeSequence) throw Conflict();
            return ValueTask.FromResult(snapshot.results);
        }, linked.Token).ConfigureAwait(false);
    }

    private async ValueTask<bool> IsAssetHealthyAsync(AssetDescriptor asset, CancellationToken token)
    {
        try { await VerifyAssetAsync(asset, token).ConfigureAwait(false); return true; }
        catch (OperationCanceledException) { throw; }
        catch (UseCaseException) { return false; }
    }
}
