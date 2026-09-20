using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Maps;

public sealed partial class MapService
{
    public ValueTask<MapSaveResult> SaveDraftAsync(SaveMapDraft request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateSave(request);
        return executor.ExecuteAsync(request.OperationId, "MapDraft.Save.v1", Permission.EditDraftMap, request, SaveCoreAsync, cancellationToken);
    }

    private static void ValidateSave(SaveMapDraft request)
    {
        if (request.DocumentId == Guid.Empty || request.RevisionId == Guid.Empty || request.BurialSiteId == Guid.Empty ||
            request.ExpectedDocumentRevision < 0 || request.ExpectedRevision < 0) throw Invalid();
        InputValidation.Text(request.InternalNameRaw, "地図名", 512, required: true);
        InputValidation.Text(request.Reason, "変更理由", 2048, required: request.ExpectedRevision != 0);
        ValidateDraft(request.Content);
    }

    private static async ValueTask<MapSaveResult> SaveCoreAsync(WorkspaceOperation operation, SaveMapDraft request, CancellationToken token)
    {
        var repository = operation.Transaction.Maps;
        var document = await repository.FindDocumentAsync(request.DocumentId, token).ConfigureAwait(false);
        var documentBefore = document is null ? null : new { document.BurialSiteId, document.InternalNameRaw };
        CheckRevision(request.DocumentId, request.ExpectedDocumentRevision, document);
        if (document is null)
        {
            if (request.ExpectedRevision != 0 || request.BaseRevisionId is not null || await operation.Transaction.Burials.FindSiteAsync(request.BurialSiteId, token).ConfigureAwait(false) is null) throw Invalid();
            document = new MapDocument { Id = request.DocumentId, BurialSiteId = request.BurialSiteId, InternalNameRaw = request.InternalNameRaw, Status = MapDocumentStatus.Active };
            repository.Add(document);
        }
        else
        {
            if (document.Status != MapDocumentStatus.Active || document.BurialSiteId != request.BurialSiteId) throw new UseCaseException("MAP_DOCUMENT_IMMUTABLE", "地図文書の施設は変更できません。");
            document.InternalNameRaw = request.InternalNameRaw;
            repository.Update(document);
        }

        var revision = await repository.FindRevisionAsync(request.RevisionId, token).ConfigureAwait(false);
        CheckRevision(request.RevisionId, request.ExpectedRevision, revision);
        var documentRevisions = await repository.RevisionsAsync(document.Id, token).ConfigureAwait(false);
        IReadOnlyList<MapShape> oldShapes = [];
        if (revision is null)
        {
            if (documentRevisions.Any(value => value.Status == MapRevisionStatus.Draft)) throw new UseCaseException("MAP_DRAFT_EXISTS", "この地図文書にはすでに下書きがあります。");
            await ValidateBaseAsync(repository, request.BaseRevisionId, document.Id, token).ConfigureAwait(false);
            await ValidateNewShapeIdsAsync(repository, documentRevisions, request.BaseRevisionId, request.Content.Shapes, token).ConfigureAwait(false);
            revision = new MapRevision { Id = request.RevisionId, MapDocumentId = document.Id, Version = checked((documentRevisions.Count == 0 ? 0 : documentRevisions.Max(value => value.Version)) + 1), BaseRevisionId = request.BaseRevisionId, Status = MapRevisionStatus.Draft, CoordinateUnit = CoordinateUnit.LocalUnit };
            repository.Add(revision);
        }
        else
        {
            if (revision.MapDocumentId != document.Id || revision.Status != MapRevisionStatus.Draft) throw new UseCaseException("MAP_REVISION_IMMUTABLE", "公開済みまたは過去の地図版は編集できません。新しい下書きを作成してください。");
            if (revision.BaseRevisionId != request.BaseRevisionId) throw new UseCaseException("MAP_BASE_IMMUTABLE", "下書きの複製元は変更できません。");
            oldShapes = await repository.ShapesAsync(revision.Id, token).ConfigureAwait(false);
            await ValidateNewShapeIdsAsync(repository, documentRevisions, revision.BaseRevisionId, request.Content.Shapes, token, oldShapes).ConfigureAwait(false);
            repository.Update(revision);
        }

        var internalAsset = await ResolveAssetAsync(repository, request.Content.InternalBackground, AssetKind.InternalMapImage, null, token).ConfigureAwait(false);
        var visitorAsset = await ResolveAssetAsync(repository, request.Content.VisitorBackground, AssetKind.VisitorMapImage, null, token).ConfigureAwait(false);
        await ValidateShapeSpacesAsync(operation.Transaction, request.BurialSiteId, request.Content.Shapes, token).ConfigureAwait(false);
        var before = request.ExpectedRevision == 0 ? null : ToContent(revision, oldShapes);
        var approvalId = await MatchingApprovalAsync(repository, document.Id, request.Content, visitorAsset, token).ConfigureAwait(false);
        ApplyContent(revision, request.Content, internalAsset, visitorAsset);
        revision.VisitorBackgroundApprovalId = approvalId;
        var oldById = oldShapes.ToDictionary(value => value.ShapeId);
        var savedShapes = new List<MapShape>();
        foreach (var shape in request.Content.Shapes)
        {
            var digest = MapContentDigest.Evidence(request.Content, shape, internalAsset);
            var verificationId = await ValidVerificationIdAsync(repository, document.Id, shape, digest, token).ConfigureAwait(false);
            if (oldById.Remove(shape.ShapeId, out var row)) ApplyShape(row, shape, verificationId);
            else { row = ToEntity(revision.Id, shape, verificationId); repository.Add(row); }
            savedShapes.Add(row);
        }
        foreach (var removed in oldById.Values) repository.Remove(removed);

        operation.Audit(nameof(MapDocument), document.Id, request.ExpectedDocumentRevision == 0 ? "Create" : "Update", request.Reason, new { before = documentBefore, after = new { document.BurialSiteId, document.InternalNameRaw } });
        operation.Audit(nameof(MapRevision), revision.Id, request.ExpectedRevision == 0 ? "CreateDraft" : "UpdateDraft", request.Reason, new { before, after = ToContent(revision, savedShapes), revision.Version, revision.BaseRevisionId, revision.ContentDigest });
        return new(document.Id, checked(request.ExpectedDocumentRevision + 1), revision.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private static async ValueTask ValidateBaseAsync(IMapRepository repository, Guid? baseId, Guid documentId, CancellationToken token)
    {
        if (baseId is null) return;
        var value = await repository.FindRevisionAsync(baseId.Value, token).ConfigureAwait(false);
        if (value is null || value.MapDocumentId != documentId || value.Status is MapRevisionStatus.Draft) throw new UseCaseException("MAP_BASE_INVALID", "複製元は同じ地図文書の公開済みまたは過去版にしてください。");
    }

    private static async ValueTask ValidateNewShapeIdsAsync(IMapRepository repository, IReadOnlyList<MapRevision> revisions, Guid? baseId,
        IReadOnlyList<MapShapeDraft> shapes, CancellationToken token, IReadOnlyList<MapShape>? current = null)
    {
        var reusable = new HashSet<Guid>(current?.Select(value => value.ShapeId) ?? []);
        if (baseId is { } source)
            foreach (var shape in await repository.ShapesAsync(source, token).ConfigureAwait(false)) reusable.Add(shape.ShapeId);
        var seen = new HashSet<Guid>();
        foreach (var shape in shapes)
        {
            if (!seen.Add(shape.ShapeId)) throw Invalid();
            if (reusable.Contains(shape.ShapeId)) continue;
            foreach (var revision in revisions)
                if ((await repository.ShapesAsync(revision.Id, token).ConfigureAwait(false)).Any(value => value.ShapeId == shape.ShapeId))
                    throw new UseCaseException("MAP_SHAPE_ID_REUSED", "新しい図形には新しい識別子を指定してください。");
        }
    }

    private static async ValueTask ValidateShapeSpacesAsync(IWorkspaceTransaction transaction, Guid siteId, IReadOnlyList<MapShapeDraft> shapes, CancellationToken token)
    {
        foreach (var spaceId in shapes.Where(value => value.BurialSpaceId is not null).Select(value => value.BurialSpaceId!.Value).Distinct())
        {
            var space = await transaction.Burials.FindSpaceAsync(spaceId, token).ConfigureAwait(false);
            if (space is null || space.IsDeleted || space.BurialSiteId != siteId) throw new UseCaseException("MAP_SPACE_INVALID", "紐付け先の区画と地図の施設を確認してください。");
        }
    }

    private static async ValueTask<AssetDescriptor?> ResolveAssetAsync(IMapRepository repository, MapBackgroundInput? input, AssetKind kind, MetadataPolicy? policy, CancellationToken token)
    {
        if (input is null) return null;
        var asset = await repository.FindAssetAsync(input.AssetId, token).ConfigureAwait(false);
        RequireAsset(asset, kind, policy);
        return asset;
    }

    private static void ApplyContent(MapRevision row, MapDraftInput content, AssetDescriptor? internalAsset, AssetDescriptor? visitorAsset)
    {
        row.SchemaVersion = "1"; row.CoordinateUnit = CoordinateUnit.LocalUnit; row.CanvasWidth = content.CanvasWidth; row.CanvasHeight = content.CanvasHeight;
        row.InternalBackgroundAssetId = internalAsset?.Id; row.InternalBackgroundScale = content.InternalBackground?.Scale ?? 1; row.InternalBackgroundOffsetX = content.InternalBackground?.OffsetX ?? 0; row.InternalBackgroundOffsetY = content.InternalBackground?.OffsetY ?? 0;
        row.VisitorBackgroundAssetId = visitorAsset?.Id; row.VisitorBackgroundScale = content.VisitorBackground?.Scale ?? 1; row.VisitorBackgroundOffsetX = content.VisitorBackground?.OffsetX ?? 0; row.VisitorBackgroundOffsetY = content.VisitorBackground?.OffsetY ?? 0;
        row.VisitorBackgroundApprovalId = null;
        row.ContentDigest = MapContentDigest.Revision(content, internalAsset, visitorAsset);
    }

    private static MapShape ToEntity(Guid revisionId, MapShapeDraft input, Guid? verificationId) => new()
    {
        MapRevisionId = revisionId, ShapeId = input.ShapeId, ShapeKind = ShapeKind.Rectangle, X = input.Bounds.X, Y = input.Bounds.Y,
        Width = input.Bounds.Width, Height = input.Bounds.Height, RotationDegrees = 0, BurialSpaceId = input.BurialSpaceId, VerificationRecordId = verificationId, DisplayOrder = input.ZIndex
    };

    private static void ApplyShape(MapShape row, MapShapeDraft input, Guid? verificationId)
    {
        row.ShapeKind = ShapeKind.Rectangle; row.X = input.Bounds.X; row.Y = input.Bounds.Y; row.Width = input.Bounds.Width; row.Height = input.Bounds.Height;
        row.RotationDegrees = 0; row.BurialSpaceId = input.BurialSpaceId; row.VerificationRecordId = verificationId; row.DisplayOrder = input.ZIndex;
    }

    private static async ValueTask<Guid?> ValidVerificationIdAsync(IMapRepository repository, Guid documentId, MapShapeDraft shape, string digest, CancellationToken token)
    {
        if (shape.VerificationRecordId is not { } id) return null;
        var evidence = await repository.FindVerificationAsync(id, token).ConfigureAwait(false);
        return evidence is not null && evidence.MapDocumentId == documentId && evidence.ShapeId == shape.ShapeId && evidence.BurialSpaceId == shape.BurialSpaceId && evidence.ContentDigest == digest ? id : null;
    }
}
