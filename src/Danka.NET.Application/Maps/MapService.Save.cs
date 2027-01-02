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
            await ValidateNewShapeIdsAsync(repository, document.Id, request.BaseRevisionId, request.Content.Shapes, token).ConfigureAwait(false);
            revision = new MapRevision { Id = request.RevisionId, MapDocumentId = document.Id, Version = checked((documentRevisions.Count == 0 ? 0 : documentRevisions.Max(value => value.Version)) + 1), BaseRevisionId = request.BaseRevisionId, Status = MapRevisionStatus.Draft, CoordinateUnit = CoordinateUnit.LocalUnit };
            repository.Add(revision);
        }
        else
        {
            if (revision.MapDocumentId != document.Id || revision.Status != MapRevisionStatus.Draft) throw new UseCaseException("MAP_REVISION_IMMUTABLE", "公開済みまたは過去の地図版は編集できません。新しい下書きを作成してください。");
            if (revision.BaseRevisionId != request.BaseRevisionId) throw new UseCaseException("MAP_BASE_IMMUTABLE", "下書きの複製元は変更できません。");
            oldShapes = await repository.ShapesAsync(revision.Id, token).ConfigureAwait(false);
            await ValidateNewShapeIdsAsync(repository, document.Id, revision.BaseRevisionId, request.Content.Shapes, token, oldShapes).ConfigureAwait(false);
            repository.Update(revision);
        }

        var internalAsset = await ResolveAssetAsync(repository, request.Content.InternalBackground, AssetKind.InternalMapImage, null, token).ConfigureAwait(false);
        var visitorAsset = await ResolveAssetAsync(repository, request.Content.VisitorBackground, AssetKind.VisitorMapImage, null, token).ConfigureAwait(false);
        await ValidateShapeSpacesAsync(operation.Transaction, request.BurialSiteId, request.Content.Shapes, token).ConfigureAwait(false);
        var before = request.ExpectedRevision == 0 ? null : ToContent(revision, oldShapes);
        var approvalId = await MatchingApprovalAsync(repository, document.Id, request.Content, visitorAsset, token).ConfigureAwait(false);
        ApplyMarkers(repository, revision, request.Content.Markers ?? []);
        ApplyContent(revision, request.Content, internalAsset, visitorAsset);
        revision.VisitorBackgroundApprovalId = approvalId;
        var oldById = oldShapes.ToDictionary(value => value.ShapeId);
        var savedShapes = new List<MapShape>();
        var evidence = await repository.EvidenceAsync(request.Content.Shapes.Select(s => s.VerificationRecordId).OfType<Guid>().Distinct().ToArray(), token).ConfigureAwait(false);
        foreach (var shape in request.Content.Shapes)
        {
            var verificationId = shape.VerificationRecordId is { } id && evidence.TryGetValue(id, out var record)
                && record.MapDocumentId == document.Id && record.ShapeId == shape.ShapeId && record.BurialSpaceId == shape.BurialSpaceId
                && record.ContentDigest == MapContentDigest.Evidence(request.Content, shape, internalAsset) ? (Guid?)id : null;
            if (!oldById.Remove(shape.ShapeId, out var row))
            {
                row = new MapShape { MapRevisionId = revision.Id, ShapeId = shape.ShapeId };
                repository.Add(row);
            }
            ApplyShape(row, shape, verificationId);
            savedShapes.Add(row);
        }
        foreach (var removed in oldById.Values) repository.Remove(removed);

        operation.Audit(nameof(MapDocument), document.Id, request.ExpectedDocumentRevision == 0 ? "Create" : "Update", new { before = documentBefore, after = new { document.BurialSiteId, document.InternalNameRaw } });
        var after = ToContent(revision, savedShapes);
        if (before is not null)
        {
            var unchanged = after.Shapes.Intersect(before.Shapes).Select(shape => shape.ShapeId).ToHashSet();
            before = before with { Shapes = before.Shapes.Where(shape => !unchanged.Contains(shape.ShapeId)).ToArray() };
            after = after with { Shapes = after.Shapes.Where(shape => !unchanged.Contains(shape.ShapeId)).ToArray() };
        }
        operation.Audit(nameof(MapRevision), revision.Id, request.ExpectedRevision == 0 ? "CreateDraft" : "UpdateDraft", new { before, after, shapeDelta = before is not null, revision.Version, revision.BaseRevisionId, revision.ContentDigest });
        return new(document.Id, checked(request.ExpectedDocumentRevision + 1), revision.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private static async ValueTask ValidateBaseAsync(IMapRepository repository, Guid? baseId, Guid documentId, CancellationToken token)
    {
        if (baseId is null) return;
        var value = await repository.FindRevisionAsync(baseId.Value, token).ConfigureAwait(false);
        if (value is null || value.MapDocumentId != documentId || value.Status is MapRevisionStatus.Draft) throw new UseCaseException("MAP_BASE_INVALID", "複製元は同じ地図文書の公開済みまたは過去版にしてください。");
    }

    private static async ValueTask ValidateNewShapeIdsAsync(IMapRepository repository, Guid documentId, Guid? baseId,
        IReadOnlyList<MapShapeDraft> shapes, CancellationToken token, IReadOnlyList<MapShape>? current = null)
    {
        var reusable = new HashSet<Guid>(current?.Select(value => value.ShapeId) ?? []);
        if (baseId is { } source)
            foreach (var shape in await repository.ShapesAsync(source, token).ConfigureAwait(false)) reusable.Add(shape.ShapeId);
        var seen = shapes.Select(shape => shape.ShapeId).ToHashSet();
        if (seen.Count != shapes.Count) throw Invalid();
        seen.ExceptWith(reusable);
        if (seen.Count != 0 && seen.Overlaps(await repository.ShapeIdsAsync(documentId, token).ConfigureAwait(false)))
            throw new UseCaseException("MAP_SHAPE_ID_REUSED", "新しい図形には新しい識別子を指定してください。");
    }

    private static async ValueTask ValidateShapeSpacesAsync(IWorkspaceTransaction transaction, Guid siteId, IReadOnlyList<MapShapeDraft> shapes, CancellationToken token)
    {
        var spaces = await transaction.Maps.SiteChecksAsync(siteId, token).ConfigureAwait(false);
        if (shapes.Any(shape => shape.BurialSpaceId is { } id && !spaces.ContainsKey(id)))
            throw new UseCaseException("MAP_SPACE_INVALID", "図形に設定した区画と、区画図の施設を確認してください。");
        if (shapes.Any(shape => shape.LocationNodeId.HasValue))
        {
            var locations = await transaction.Burials.LocationsAsync(siteId, token).ConfigureAwait(false);
            var available = locations.Select(location => location.Id).ToHashSet();
            if (shapes.Any(shape => shape.LocationNodeId is { } id && !available.Contains(id)))
                throw new UseCaseException("MAP_LOCATION_INVALID", "枠には同じ施設の区域や棚を選んでください。");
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
        row.SchemaVersion = MapRevision.CurrentSchemaVersion;
        row.CoordinateUnit = CoordinateUnit.LocalUnit; row.CanvasWidth = content.CanvasWidth; row.CanvasHeight = content.CanvasHeight;
        row.InternalBackgroundAssetId = internalAsset?.Id; row.InternalBackgroundScale = content.InternalBackground?.Scale ?? 1; row.InternalBackgroundOffsetX = content.InternalBackground?.OffsetX ?? 0; row.InternalBackgroundOffsetY = content.InternalBackground?.OffsetY ?? 0;
        row.VisitorBackgroundAssetId = visitorAsset?.Id; row.VisitorBackgroundScale = content.VisitorBackground?.Scale ?? 1; row.VisitorBackgroundOffsetX = content.VisitorBackground?.OffsetX ?? 0; row.VisitorBackgroundOffsetY = content.VisitorBackground?.OffsetY ?? 0;
        row.VisitorBackgroundApprovalId = null;
        row.ContentDigest = MapContentDigest.Revision(content, internalAsset, visitorAsset);
    }

    private static void ApplyMarkers(IMapRepository repository, MapRevision revision, IReadOnlyList<MapMarkerDraft> markers)
    {
        var remaining = revision.Facilities.ToDictionary(value => value.MarkerId);
        foreach (var marker in markers)
        {
            if (!remaining.Remove(marker.Id, out var row))
            {
                row = new MapFacility { MapRevisionId = revision.Id, MarkerId = marker.Id };
                revision.Facilities.Add(row);
            }
            row.LabelRaw = marker.LabelRaw; row.Kind = marker.Kind; row.X = marker.Position.X; row.Y = marker.Position.Y;
        }
        foreach (var removed in remaining.Values)
        {
            repository.Remove(removed);
            revision.Facilities.Remove(removed);
        }
    }

    private static void ApplyShape(MapShape row, MapShapeDraft input, Guid? verificationId)
    {
        row.ShapeKind = input.Polygon is null ? ShapeKind.Rectangle : ShapeKind.Polygon;
        row.Role = input.Role; row.StylePreset = input.StylePreset; row.IsLocked = input.IsLocked;
        row.LocationNodeId = input.LocationNodeId; row.LabelRaw = input.LabelRaw;
        row.Polygon = input.Polygon; row.RotationDegrees = input.RotationDegrees;
        row.X = input.Bounds.X; row.Y = input.Bounds.Y; row.Width = input.Bounds.Width; row.Height = input.Bounds.Height;
        row.BurialSpaceId = input.BurialSpaceId; row.VerificationRecordId = verificationId; row.DisplayOrder = input.ZIndex;
    }
}
