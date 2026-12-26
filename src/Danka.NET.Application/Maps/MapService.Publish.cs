using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Maps;

public sealed partial class MapService
{
    public ValueTask<MapSaveResult> VerifyShapeAsync(VerifyMapShape request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RevisionId == Guid.Empty || request.ShapeId == Guid.Empty || request.ExpectedRevision < 1 || request.Result is not (VerificationStatus.Confirmed or VerificationStatus.NeedsReview)) throw Invalid();
        InputValidation.Text(request.Reason, "照合理由", 4096, required: true);
        return executor.ExecuteAsync(request.OperationId, "MapShape.Verify.v1", Permission.EditDraftMap, request,
            (operation, input, token) => VerifyCoreAsync(operation, new(input.OperationId, input.RevisionId, input.ExpectedRevision,
                [input.ShapeId], input.Result, input.Reason), token), cancellationToken);
    }

    public ValueTask<MapSaveResult> VerifyShapesAsync(VerifyMapShapes request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RevisionId == Guid.Empty || request.ExpectedRevision < 1 || request.ShapeIds is not { Count: >= 1 and <= 1000 } ||
            request.Result is not (VerificationStatus.Confirmed or VerificationStatus.NeedsReview)) throw Invalid();
        InputValidation.Text(request.Reason, "照合理由", 4096, required: true);
        return executor.ExecuteAsync(request.OperationId, "MapShapes.Verify.v1", Permission.EditDraftMap,
            request with { ShapeIds = request.ShapeIds.ToArray() }, VerifyCoreAsync, cancellationToken);
    }

    public ValueTask<MapSaveResult> PublishAsync(PublishMap request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RevisionId == Guid.Empty || request.ExpectedRevision < 1) throw Invalid();
        InputValidation.Text(request.Reason, "公開理由", 2048);
        long verified = -1;
        return executor.ExecuteAsync(request.OperationId, "MapRevision.Publish.v1", Permission.PublishMap, request,
            (operation, input, ct) => operation.Transaction.ContentChangeSequence == verified
                ? PublishCoreAsync(operation, input, ct) : throw Conflict(), cancellationToken,
            prepare: async ct => verified = await VerifyBackgroundsAsync(request.RevisionId, request.ExpectedRevision, Permission.PublishMap, ct).ConfigureAwait(false));
    }

    public ValueTask<MapSaveResult> ApproveVisitorBackgroundAsync(ApproveVisitorBackground request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RevisionId == Guid.Empty || request.ExpectedRevision < 1) throw Invalid();
        InputValidation.Text(request.Reason, "背景承認理由", 2048, required: true);
        long verified = -1;
        return executor.ExecuteAsync(request.OperationId, "MapVisitorBackground.Approve.v1", Permission.ApproveVisitorBackground, request,
            (operation, input, ct) => operation.Transaction.ContentChangeSequence == verified
                ? ApproveCoreAsync(operation, input, ct) : throw Conflict(), cancellationToken,
            prepare: async ct => verified = await VerifyBackgroundsAsync(request.RevisionId, request.ExpectedRevision, Permission.ApproveVisitorBackground, ct).ConfigureAwait(false));
    }

    public ValueTask<LedgerSaveResult> RevokeVisitorBackgroundAsync(RevokeVisitorBackground request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ApprovalId == Guid.Empty || request.ExpectedRevision < 1) throw Invalid();
        InputValidation.Text(request.Reason, "背景承認取消理由", 2048, required: true);
        return executor.ExecuteAsync(request.OperationId, "MapVisitorBackground.Revoke.v1", Permission.ApproveVisitorBackground, request, RevokeCoreAsync, cancellationToken);
    }

    private static async ValueTask<MapSaveResult> VerifyCoreAsync(WorkspaceOperation operation, VerifyMapShapes request, CancellationToken token)
    {
        var repository = operation.Transaction.Maps;
        var revision = await repository.FindRevisionAsync(request.RevisionId, token).ConfigureAwait(false);
        CheckRevision(request.RevisionId, request.ExpectedRevision, revision);
        if (revision!.Status != MapRevisionStatus.Draft) throw new UseCaseException("MAP_REVISION_IMMUTABLE", "公開済みまたは過去の地図版は照合できません。");
        var document = await repository.FindDocumentAsync(revision.MapDocumentId, token).ConfigureAwait(false) ?? throw Invalid();
        var selected = request.ShapeIds.ToHashSet();
        if (selected.Count != request.ShapeIds.Count || selected.Contains(Guid.Empty)) throw Invalid();
        var shapes = await repository.ShapesAsync(revision.Id, token).ConfigureAwait(false);
        var content = ToContent(revision, shapes);
        var checks = await repository.SiteChecksAsync(document.BurialSiteId, token).ConfigureAwait(false);
        var internalAsset = await ResolveAssetAsync(repository, revision.InternalBackgroundAssetId is { } id ? new(id, revision.InternalBackgroundScale, revision.InternalBackgroundOffsetX, revision.InternalBackgroundOffsetY) : null, AssetKind.InternalMapImage, null, token).ConfigureAwait(false);
        for (var index = 0; index < shapes.Count; index++)
        {
            var shape = shapes[index];
            if (!selected.Remove(shape.ShapeId)) continue;
            token.ThrowIfCancellationRequested();
            if (shape.BurialSpaceId is not { } spaceId) throw new UseCaseException("MAP_SHAPE_UNLINKED", "紐付け済みの図形だけを照合できます。");
            if (!checks.ContainsKey(spaceId)) throw new UseCaseException("MAP_SPACE_INVALID", "紐付け先の区画を確認してください。");
            var evidence = new MapVerificationRecord
            {
                Id = Guid.NewGuid(), MapDocumentId = document.Id, SourceRevisionId = revision.Id, ShapeId = shape.ShapeId, BurialSpaceId = spaceId,
                ContentDigest = MapContentDigest.Evidence(content, content.Shapes[index], internalAsset), Result = request.Result,
                CheckedByUserId = operation.ActorId, CheckedAtUtc = operation.Time, ReasonRaw = request.Reason
            };
            repository.Add(evidence);
            shape.VerificationRecordId = evidence.Id;
            operation.Audit(nameof(MapVerificationRecord), evidence.Id, "Verify", request.Reason, new { revision.Id, shape.ShapeId, spaceId, request.Result, evidence.ContentDigest });
        }
        if (selected.Count != 0) throw new UseCaseException("MAP_SHAPE_UNLINKED", "対象の図形を確認してください。");
        repository.Update(revision);
        return new(document.Id, document.Revision, revision.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private async ValueTask<MapSaveResult> PublishCoreAsync(WorkspaceOperation operation, PublishMap request, CancellationToken token)
    {
        var repository = operation.Transaction.Maps;
        var revision = await repository.FindRevisionAsync(request.RevisionId, token).ConfigureAwait(false);
        CheckRevision(request.RevisionId, request.ExpectedRevision, revision);
        if (revision!.Status != MapRevisionStatus.Draft) throw new UseCaseException("MAP_REVISION_IMMUTABLE", "公開できるのは下書きだけです。");
        var document = await repository.FindDocumentAsync(revision.MapDocumentId, token).ConfigureAwait(false) ?? throw Invalid();
        var content = ToContent(revision, await repository.ShapesAsync(revision.Id, token).ConfigureAwait(false));
        ValidateDraft(content);
        var internalAsset = await ResolveAssetAsync(repository, content.InternalBackground, AssetKind.InternalMapImage, null, token).ConfigureAwait(false);
        var visitorAsset = await ResolveAssetAsync(repository, content.VisitorBackground, AssetKind.VisitorMapImage, MetadataPolicy.ReencodedWithoutMetadata, token).ConfigureAwait(false);
        if (revision.ContentDigest != MapContentDigest.Revision(content, internalAsset, visitorAsset))
            throw new UseCaseException("MAP_DIGEST_INVALID", "地図の保存内容を確認できません。下書きを読み直してください。");
        await ValidateVisitorApprovalAsync(repository, document, revision, token).ConfigureAwait(false);
        var issues = await PublicationIssuesAsync(operation.Transaction, document, revision, token).ConfigureAwait(false);
        if (issues.Count != 0 && string.IsNullOrWhiteSpace(request.Reason)) throw new UseCaseException("MAP_PUBLICATION_REASON_REQUIRED", "未紐付け・未確認・要確認の区画を含む公開には理由が必要です。");

        var old = document.PublishedRevisionId is { } publishedId ? await repository.FindRevisionAsync(publishedId, token).ConfigureAwait(false) : null;
        if (old is not null)
        {
            if (old.MapDocumentId != document.Id || old.Status != MapRevisionStatus.Published) throw new UseCaseException("MAP_PUBLICATION_INVALID", "現在の公開版を確認してください。");
            await repository.SupersedeAsync(old, token).ConfigureAwait(false);
            operation.Audit(nameof(MapRevision), old.Id, "Supersede", request.Reason, new { before = MapRevisionStatus.Published, after = MapRevisionStatus.Superseded });
        }
        revision.Status = MapRevisionStatus.Published; revision.PublishedByUserId = operation.ActorId; revision.PublishedAtUtc = operation.Time;
        revision.PublicationNoteRaw = issues.Count == 0 ? null : request.Reason;
        document.PublishedRevisionId = revision.Id;
        repository.Update(revision); repository.Update(document);
        operation.Audit(nameof(MapRevision), revision.Id, "Publish", request.Reason, new { issues, revision.PublicationNoteRaw });
        operation.Audit(nameof(MapDocument), document.Id, "SetPublishedRevision", request.Reason, new { document.PublishedRevisionId });
        return new(document.Id, checked(document.Revision + 1), revision.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private async ValueTask<MapSaveResult> ApproveCoreAsync(WorkspaceOperation operation, ApproveVisitorBackground request, CancellationToken token)
    {
        var repository = operation.Transaction.Maps;
        var revision = await repository.FindRevisionAsync(request.RevisionId, token).ConfigureAwait(false);
        CheckRevision(request.RevisionId, request.ExpectedRevision, revision);
        if (revision!.Status != MapRevisionStatus.Draft || revision.VisitorBackgroundAssetId is not { } assetId) throw new UseCaseException("MAP_VISITOR_BACKGROUND_INVALID", "下書きに来訪者用背景を指定してください。");
        var document = await repository.FindDocumentAsync(revision.MapDocumentId, token).ConfigureAwait(false) ?? throw Invalid();
        var asset = await repository.FindAssetAsync(assetId, token).ConfigureAwait(false);
        RequireAsset(asset, AssetKind.VisitorMapImage, MetadataPolicy.ReencodedWithoutMetadata);
        await ValidateVisitorOriginAsync(repository, asset!, token).ConfigureAwait(false);
        var background = new MapBackgroundInput(assetId, revision.VisitorBackgroundScale, revision.VisitorBackgroundOffsetX, revision.VisitorBackgroundOffsetY);
        var approval = new VisitorBackgroundApproval
        {
            Id = Guid.NewGuid(), MapDocumentId = document.Id, AssetId = assetId, PlaintextSha256 = asset.PlaintextSha256,
            PlacementDigest = MapContentDigest.VisitorPlacement(background, asset.PlaintextSha256, revision.CanvasWidth, revision.CanvasHeight), Status = ApprovalStatus.Approved,
            ApprovedByUserId = operation.ActorId, ApprovedAtUtc = operation.Time, ReviewNoteRaw = request.Reason
        };
        repository.Add(approval);
        revision.VisitorBackgroundApprovalId = approval.Id;
        repository.Update(revision);
        operation.Audit(nameof(VisitorBackgroundApproval), approval.Id, "Approve", request.Reason, new { revision.Id, approval.AssetId, approval.PlacementDigest });
        return new(document.Id, document.Revision, revision.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private static async ValueTask<LedgerSaveResult> RevokeCoreAsync(WorkspaceOperation operation, RevokeVisitorBackground request, CancellationToken token)
    {
        var approval = await operation.Transaction.Maps.FindApprovalAsync(request.ApprovalId, token).ConfigureAwait(false);
        CheckRevision(request.ApprovalId, request.ExpectedRevision, approval);
        if (approval!.Status != ApprovalStatus.Approved) throw new UseCaseException("MAP_APPROVAL_REVOKED", "この背景承認はすでに取り消されています。");
        approval.Status = ApprovalStatus.Revoked;
        operation.Audit(nameof(VisitorBackgroundApproval), approval.Id, "Revoke", request.Reason, new { before = ApprovalStatus.Approved, after = ApprovalStatus.Revoked });
        return new(approval.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private async ValueTask<long> VerifyBackgroundsAsync(Guid revisionId, long expected, Permission permission, CancellationToken token)
    {
        var snapshot = await executor.ReadAsync(permission, async (transaction, ct) =>
        {
            var repository = transaction.Maps;
            var revision = await repository.FindRevisionAsync(revisionId, ct).ConfigureAwait(false);
            CheckRevision(revisionId, expected, revision);
            var descriptors = new List<AssetDescriptor>();
            if (permission == Permission.ApproveVisitorBackground)
            {
                if (revision!.VisitorBackgroundAssetId is not { } id)
                    throw new UseCaseException("MAP_VISITOR_BACKGROUND_INVALID", "下書きに来訪者用背景を指定してください。");
                var asset = await repository.FindAssetAsync(id, ct).ConfigureAwait(false);
                RequireAsset(asset, AssetKind.VisitorMapImage, MetadataPolicy.ReencodedWithoutMetadata);
                await ValidateVisitorOriginAsync(repository, asset, ct).ConfigureAwait(false);
                descriptors.Add(asset);
            }
            else
            {
                var revisions = await repository.RevisionsAsync(revision!.MapDocumentId, ct).ConfigureAwait(false);
                var ids = revisions.SelectMany(value => new[] { value.InternalBackgroundAssetId, value.VisitorBackgroundAssetId }).OfType<Guid>().Distinct();
                foreach (var id in ids)
                    descriptors.Add(await repository.FindAssetAsync(id, ct).ConfigureAwait(false) ?? throw AssetCorrupt());
            }
            return (transaction.ContentChangeSequence, descriptors);
        }, token).ConfigureAwait(false);
        foreach (var descriptor in snapshot.descriptors) await VerifyAssetAsync(descriptor, token).ConfigureAwait(false);
        return snapshot.ContentChangeSequence;
    }

    internal static async ValueTask ValidateVisitorApprovalAsync(IMapRepository repository, MapDocument document, MapRevision revision, CancellationToken token)
    {
        if (revision.VisitorBackgroundAssetId is null) return;
        if (revision.VisitorBackgroundApprovalId is not { } approvalId) throw new UseCaseException("MAP_VISITOR_BACKGROUND_UNAPPROVED", "来訪者用背景は承認してから公開してください。");
        var asset = await repository.FindAssetAsync(revision.VisitorBackgroundAssetId.Value, token).ConfigureAwait(false);
        RequireAsset(asset, AssetKind.VisitorMapImage, MetadataPolicy.ReencodedWithoutMetadata);
        await ValidateVisitorOriginAsync(repository, asset!, token).ConfigureAwait(false);
        var approval = await repository.FindApprovalAsync(approvalId, token).ConfigureAwait(false);
        var background = new MapBackgroundInput(asset!.Id, revision.VisitorBackgroundScale, revision.VisitorBackgroundOffsetX, revision.VisitorBackgroundOffsetY);
        if (approval is null || approval.Status != ApprovalStatus.Approved || approval.MapDocumentId != document.Id || approval.AssetId != asset.Id ||
            approval.PlaintextSha256 != asset.PlaintextSha256 || approval.PlacementDigest != MapContentDigest.VisitorPlacement(background, asset.PlaintextSha256, revision.CanvasWidth, revision.CanvasHeight))
            throw new UseCaseException("MAP_VISITOR_BACKGROUND_UNAPPROVED", "来訪者用背景の素材または配置を承認し直してください。");
    }

    private static async ValueTask<List<MapDiagnostic>> PublicationIssuesAsync(IReadOnlyWorkspaceTransaction transaction, MapDocument document, MapRevision revision, CancellationToken token)
    {
        var issues = new List<MapDiagnostic>();
        var shapes = await transaction.Maps.ShapesAsync(revision.Id, token).ConfigureAwait(false);
        var content = ToContent(revision, shapes);
        AssetDescriptor? internalAsset = null;
        if (revision.InternalBackgroundAssetId is { } internalAssetId)
        {
            internalAsset = await transaction.Maps.FindAssetAsync(internalAssetId, token).ConfigureAwait(false);
            RequireAsset(internalAsset, AssetKind.InternalMapImage);
        }
        var checks = await transaction.Maps.SiteChecksAsync(document.BurialSiteId, token).ConfigureAwait(false);
        var evidenceById = await transaction.Maps.EvidenceAsync(shapes.Select(s => s.VerificationRecordId).OfType<Guid>().Distinct().ToArray(), token).ConfigureAwait(false);
        var linked = new HashSet<Guid>();
        foreach (var shape in content.Shapes)
        {
            if (shape.BurialSpaceId is not { } spaceId) { issues.Add(new("UnlinkedShape", "紐付け先がない図形です。", shape.ShapeId)); continue; }
            linked.Add(spaceId);
            if (!checks.TryGetValue(spaceId, out var status)) throw new UseCaseException("MAP_SPACE_INVALID", "紐付け先の区画を確認してください。");
            if (status != VerificationStatus.Confirmed) issues.Add(new("NeedsReview", "区画の現在確認が必要です。", shape.ShapeId, spaceId));
            if (shape.VerificationRecordId is not { } evidenceId || evidenceById.GetValueOrDefault(evidenceId) is not { Result: VerificationStatus.Confirmed } evidence ||
                evidence.MapDocumentId != document.Id || evidence.ShapeId != shape.ShapeId || evidence.BurialSpaceId != spaceId ||
                evidence.ContentDigest != MapContentDigest.Evidence(content, shape, internalAsset))
                issues.Add(new("NeedsReview", "図形の照合が必要です。", shape.ShapeId, spaceId));
        }
        foreach (var id in checks.Keys.Where(id => !linked.Contains(id)))
            issues.Add(new("SpaceWithoutShape", "地図図形がない区画です。", null, id));
        return issues;
    }
}
