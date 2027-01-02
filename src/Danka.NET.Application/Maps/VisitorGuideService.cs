using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Maps;

public sealed class VisitorGuideService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, IAssetStore assets, IGuidePdfRenderer renderer, IOutputFileStore output)
{
    public async ValueTask<VisitorGuidePreview> PreviewAsync(PreviewVisitorGuide request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = session.Capture(Permission.ExportVisitorGuide);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        var selection = new ExportVisitorGuide(request.RevisionId, request.ShapeId, string.Empty, request.IncludeApprovedBackground,
            request.Entrance, request.ArrowStart, request.ArrowEnd, ZoomToSelection: request.ZoomToSelection);
        GuideSnapshot? snapshot = null;
        byte[]? pdf = null;
        try
        {
            await using (var read = await transactions.BeginReadAsync(lease.User.UserId, token).ConfigureAwait(false))
            {
                var actor = read.Actor;
                session.Commit(lease, Permission.ExportVisitorGuide, actor, static () => true);
                snapshot = await SnapshotAsync(read, selection, true, token).ConfigureAwait(false);
            }
            snapshot = await LoadBackgroundAsync(snapshot, token).ConfigureAwait(false);
            session.EnsureCurrent(lease);
            pdf = await Task.Run(() => renderer.Render(snapshot.Guide!, token), token).ConfigureAwait(false);
            await using var final = await transactions.BeginAsync(token).ConfigureAwait(false);
            var current = await SnapshotAsync(final, selection, false, token).ConfigureAwait(false);
            if (current.Identity != snapshot.Identity) throw Changed();
            var access = await final.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
            var result = session.Commit(lease, Permission.ExportVisitorGuide, access, () =>
            {
                token.ThrowIfCancellationRequested();
                return new VisitorGuidePreview(pdf);
            });
            pdf = null; // The caller owns the verified preview bytes.
            return result;
        }
        finally
        {
            if (pdf is not null) CryptographicOperations.ZeroMemory(pdf);
            if (snapshot?.Guide?.Background is { } background) CryptographicOperations.ZeroMemory(background.Png);
        }
    }

    public async ValueTask<VisitorGuideExportResult> ExportAsync(ExportVisitorGuide request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = session.Capture(Permission.ExportVisitorGuide);
        if (!request.GuideConfirmed) throw new UseCaseException("GUIDE_NOT_VERIFIED", "目的の墓所・入口・矢印・案内の見やすさを確認してください。");
        if (request.RevisionId == Guid.Empty || request.ShapeId == Guid.Empty || !string.Equals(Path.GetExtension(request.Destination), ".pdf", StringComparison.OrdinalIgnoreCase))
            throw new UseCaseException("GUIDE_INPUT_INVALID", "公開地図の対象区画とPDFの保存先を選んでください。");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        GuideSnapshot? snapshot = null;
        byte[]? pdf = null;
        try
        {
            await using (var read = await transactions.BeginReadAsync(lease.User.UserId, token).ConfigureAwait(false))
            {
                var actor = read.Actor;
                session.Commit(lease, Permission.ExportVisitorGuide, actor, static () => true);
                snapshot = await SnapshotAsync(read, request, true, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                session.EnsureCurrent(lease);
            }
            // Rendering is outside the database writer and permission lock; the owning screen still tracks its lifetime.
            snapshot = await LoadBackgroundAsync(snapshot, token).ConfigureAwait(false);
            session.EnsureCurrent(lease);
            pdf = await Task.Run(() => renderer.Render(snapshot.Guide!, token), token).ConfigureAwait(false);
            await using var file = await output.StageAsync(request.Destination, pdf, token).ConfigureAwait(false);
            await using var final = await transactions.BeginAsync(token).ConfigureAwait(false);
            var current = await SnapshotAsync(final, request, false, token).ConfigureAwait(false);
            if (current.Identity != snapshot.Identity) throw Changed();
            var access = await final.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
            return session.Commit(lease, Permission.ExportVisitorGuide, access, () =>
            {
                token.ThrowIfCancellationRequested();
                file.Complete();
                return new VisitorGuideExportResult(request.RevisionId, snapshot.Identity.Revision, pdf.LongLength);
            });
        }
        finally
        {
            if (pdf is not null) CryptographicOperations.ZeroMemory(pdf);
            if (snapshot?.Guide?.Background is { } background) CryptographicOperations.ZeroMemory(background.Png);
        }
    }

    private async ValueTask<GuideSnapshot> LoadBackgroundAsync(GuideSnapshot snapshot, CancellationToken token)
    {
        if (snapshot.Identity.Image is not { } image) return snapshot;
        var png = await assets.ReadAsync(image, token).ConfigureAwait(false);
        return snapshot with { Guide = snapshot.Guide! with { Background = snapshot.Guide.Background! with { Png = png } } };
    }

    private static async ValueTask<GuideSnapshot> SnapshotAsync(IReadOnlyWorkspaceTransaction transaction, ExportVisitorGuide request, bool createGuide, CancellationToken token)
    {
        var repository = transaction.Maps;
        var revision = await repository.FindRevisionAsync(request.RevisionId, token).ConfigureAwait(false);
        if (revision is not { Status: MapRevisionStatus.Published }) throw Changed();
        var document = await repository.FindDocumentAsync(revision.MapDocumentId, token).ConfigureAwait(false);
        if (document is not { Status: MapDocumentStatus.Active } || document.PublishedRevisionId != revision.Id) throw Changed();
        var shapes = await repository.ShapesAsync(revision.Id, token).ConfigureAwait(false);
        var selected = shapes.SingleOrDefault(value => value.ShapeId == request.ShapeId);
        if (selected?.Role != MapShapeRole.Slot || selected.BurialSpaceId is not { } spaceId || selected.VerificationRecordId is not { } evidenceId) throw Unverified();
        var space = await transaction.Burials.FindSpaceAsync(spaceId, token).ConfigureAwait(false);
        if (space is null || space.IsDeleted || space.BurialSiteId != document.BurialSiteId || space.CheckStatus != VerificationStatus.Confirmed) throw Unverified();
        if (space.RestrictionStatus != RestrictionStatus.None) throw new UseCaseException("GUIDE_RESTRICTED", "案内制限がないことを確認してから出力してください。");
        var content = MapService.ToContent(revision, shapes);
        var internalAsset = revision.InternalBackgroundAssetId is { } internalId ? await repository.FindAssetAsync(internalId, token).ConfigureAwait(false) : null;
        if (revision.InternalBackgroundAssetId is not null) MapService.RequireAsset(internalAsset, AssetKind.InternalMapImage);
        var visitorAsset = revision.VisitorBackgroundAssetId is { } visitorId ? await repository.FindAssetAsync(visitorId, token).ConfigureAwait(false) : null;
        if (revision.VisitorBackgroundAssetId is not null) MapService.RequireAsset(visitorAsset, AssetKind.VisitorMapImage, MetadataPolicy.ReencodedWithoutMetadata);
        if (revision.ContentDigest != MapContentDigest.Revision(content, internalAsset, visitorAsset)) throw Changed();
        var evidence = await repository.FindVerificationAsync(evidenceId, token).ConfigureAwait(false);
        if (evidence is not { Result: VerificationStatus.Confirmed } || evidence.MapDocumentId != document.Id || evidence.ShapeId != selected.ShapeId
            || evidence.BurialSpaceId != spaceId || evidence.ContentDigest != MapContentDigest.Evidence(content, content.Shapes.Single(value => value.ShapeId == selected.ShapeId), internalAsset)) throw Unverified();
        StoredAsset? image = null;
        long? approvalRevision = null;
        if (request.IncludeApprovedBackground)
        {
            if (visitorAsset is null || revision.VisitorBackgroundApprovalId is not { } approvalId) throw new UseCaseException("GUIDE_BACKGROUND_UNAVAILABLE", "承認済みの来訪者用背景がありません。");
            await MapService.ValidateVisitorApprovalAsync(repository, document, revision, token).ConfigureAwait(false);
            approvalRevision = (await repository.FindApprovalAsync(approvalId, token).ConfigureAwait(false))!.Revision;
            image = new(visitorAsset.Id, visitorAsset.KeyId, visitorAsset.CryptoProfileId, visitorAsset.PlaintextLength,
                visitorAsset.StoredLength, visitorAsset.PlaintextSha256, visitorAsset.CiphertextSha256);
        }
        var identity = new GuideIdentity(document.Id, document.Revision, revision.Id, revision.Revision, revision.ContentDigest,
            space.Id, space.Revision, evidence.Id, evidence.Revision, request.IncludeApprovedBackground ? revision.VisitorBackgroundApprovalId : null, approvalRevision, image);
        VisitorGuide? guide = null;
        if (createGuide)
        {
            Guid selectedId = default;
            var safeShapes = shapes.Where(shape => shape.ShapeId == selected.ShapeId || shape.Role == MapShapeRole.Structure).Select(shape =>
            {
                var id = Guid.NewGuid();
                if (shape.ShapeId == selected.ShapeId) selectedId = id;
                return new VisitorGuideShape(id, new(shape.X, shape.Y, shape.Width, shape.Height), shape.RotationDegrees, shape.Polygon,
                    shape.Role == MapShapeRole.Structure && shape.BurialSpaceId is null ? shape.LabelRaw : null);
            }).ToArray();
            guide = new(revision.CanvasWidth, revision.CanvasHeight, safeShapes, selectedId,
                image is null ? null : new([], revision.VisitorBackgroundScale, new(revision.VisitorBackgroundOffsetX, revision.VisitorBackgroundOffsetY)),
                request.Entrance, request.ArrowStart, request.ArrowEnd, FacilityMarker.From(content.Markers), request.ZoomToSelection);
        }
        return new(identity, guide);
    }

    private static UseCaseException Changed() => new("GUIDE_SOURCE_CHANGED", "公開地図が変更されています。対象を選び直してください。");
    private static UseCaseException Unverified() => new("GUIDE_UNVERIFIED", "区画と地図の照合が確認済みの対象だけを案内できます。");
    private sealed record GuideIdentity(Guid DocumentId, long DocumentRevision, Guid RevisionId, long Revision, string Digest,
        Guid SpaceId, long SpaceRevision, Guid EvidenceId, long EvidenceRevision, Guid? ApprovalId, long? ApprovalRevision, StoredAsset? Image);
    private sealed record GuideSnapshot(GuideIdentity Identity, VisitorGuide? Guide);
}
