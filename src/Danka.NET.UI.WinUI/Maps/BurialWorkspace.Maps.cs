using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private enum MapAction { Draft, ConfirmShape, FlagShape, Publish, Approve, Revoke }

    private sealed record MapSnapshot(MapDocumentDetails Document, MapRevisionDetails Version,
        IReadOnlyList<MapDiagnostic> Diagnostics, IReadOnlyDictionary<Guid, BurialSpaceListRow> Spaces)
    {
        public HashSet<Guid> Unverified { get; init; } = Diagnostics.Where(d => d.ShapeId.HasValue)
            .Select(d => d.ShapeId!.Value).ToHashSet();
    }

    private IReadOnlyList<MapDocumentDetails> mapDocuments = [];
    private MapSnapshot? mapSaved;
    private MapSnapshot? mapSource;
    private MapEditHistory mapHistory = new(1000, 700, []);
    private MapDraftInput mapContent = new(1000, 700, []);
    private string mapName = "";
    private Guid? mapSelection;
    private HashSet<Guid> mapSelected = [];
    private MapAction mapAction;
    private bool mapPending;
    private bool mapInspector;
    private int mapTab;
    private VirtualListRef? mapList;

    private MapShapeIndex? mapIndex;
    private MapShapeIndex ShapeIndex => mapIndex?.Source == mapHistory.Current ? mapIndex :
        mapIndex = new(mapHistory.Current, mapContent.CanvasWidth, mapContent.CanvasHeight);
    private MapShapeDraft? MapShape => ShapeIndex.Find(mapSelection);
    private MapDraftInput CurrentMap => mapContent with
    {
        Shapes = mapHistory.Current, Markers = mapHistory.Markers.Count == 0 ? null : mapHistory.Markers
    };
    private bool MapDirty => mapSource is { } source && (mapPending || mapAction != MapAction.Draft ||
        source.Version.Revision == 0 || mapName != source.Document.InternalNameRaw || mapContent != source.Version.Content ||
        !mapHistory.Current.SequenceEqual(source.Version.Content.Shapes) ||
        !mapHistory.Markers.SequenceEqual(source.Version.Content.Markers ?? []));
    private bool MapEditable => mapSource is { } source && (source.Version.Status == MapRevisionStatus.Draft ||
        MapPublished && !source.Document.Versions.Any(v => v.Status == MapRevisionStatus.Draft)) &&
        Allowed(Permission.EditDraftMap) && mapAction == MapAction.Draft && !mapPending;
    private bool CanSaveMap => MapDirty && mapSource?.Document.BurialSiteId == SiteId &&
        !string.IsNullOrWhiteSpace(mapName) && mapName.Length <= 512 && Allowed(MapPermission);
    private Permission MapPermission => mapAction switch
    {
        MapAction.Publish => Permission.PublishMap,
        MapAction.Approve or MapAction.Revoke => Permission.ApproveVisitorBackground,
        _ => Permission.EditDraftMap
    };

    private async Task LoadMapsAsync(CancellationToken ct)
    {
        if (SiteId is not { } site)
        {
            mapDocuments = [];
            mapSaved = null;
            DiscardMap();
            return;
        }
        if (mapSource?.Document.BurialSiteId == site && (MapDirty || mapCanvas is not null && SelectedSpaceId != MapShape?.BurialSpaceId))
        {
            if (mapPending || mapAction != MapAction.Draft)
            {
                SelectedSpaceId = MapShape?.BurialSpaceId;
                return;
            }
            SelectMapSpace();
            return;
        }
        var previous = mapSource?.Document.BurialSiteId == site ? mapSource : null;
        await ReadMapAsync(previous?.Document.Id, previous?.Version.Id, ct);
    }

    private Task OpenTargetAsync(PublishedMapTarget target, CancellationToken ct) =>
        ReadMapAsync(target.DocumentId, target.PublishedRevisionId, ct, target);

    private static UseCaseException MapChanged() =>
        new("MAP_TARGET_CHANGED", "地図の対象が変更されました。施設と版を確認して選び直してください。");

    private async Task ReadMapAsync(Guid? documentId, Guid? revisionId, CancellationToken ct, PublishedMapTarget? target = null)
    {
        if (SiteId is not { } site) throw MapChanged();
        var selected = SelectedSpaceId;
        var documents = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetMaps(site), token), ct);
        var document = documentId is not null ? documents.FirstOrDefault(d => d.Id == documentId) : documents.FirstOrDefault();
        if (document is null && documentId is { } requested)
        {
            document = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetMapDocument(requested), token), ct);
            if (document?.BurialSiteId != site) throw MapChanged();
            documents = (MapDocumentDetails[])[.. documents, document];
        }
        if (document is null)
        {
            mapDocuments = [];
            mapSaved = null;
            DiscardMap();
            return;
        }
        var summary = revisionId.HasValue ? document.Versions.SingleOrDefault(v => v.Id == revisionId)
            : document.Versions.FirstOrDefault(v => v.Status == MapRevisionStatus.Draft)
              ?? document.Versions.FirstOrDefault(v => v.Id == document.PublishedRevisionId) ?? document.Versions.FirstOrDefault();
        if (summary is null) throw MapChanged();
        var version = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetMapRevision(summary.Id), token), ct);
        if (version is null || version.MapDocumentId != document.Id || version.Revision != summary.Revision ||
            version.Status != summary.Status) throw MapChanged();
        var diagnostics = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetMapDiagnostics(version.Id), token), ct);
        var spaces = catalog.Search.Length == 0 && catalog.Filter != Filter.Trash ? Spaces :
            await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetBurialSpaceList(site), token), ct);
        if (target is not null)
        {
            if (selected is not { } spaceId || document.PublishedRevisionId != target.PublishedRevisionId ||
                version.Status != MapRevisionStatus.Published || document.InternalNameRaw != target.InternalNameRaw ||
                !version.Content.Shapes.Any(s => s.ShapeId == target.ShapeId && s.BurialSpaceId == spaceId))
                throw MapChanged();
            var latest = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetPublishedMapTargets(spaceId), token), ct);
            if (!latest.Targets.Contains(target)) throw MapChanged();
        }
        EnsureActive(ct);
        if (site != SiteId || selected != SelectedSpaceId) throw MapChanged();
        var same = version.Id == mapSource?.Version.Id;
        var keep = same && (mapPending || selected is null || selected == MapShape?.BurialSpaceId) ? mapSelected : null;
        mapDocuments = documents;
        mapSaved = new(document, version, diagnostics, IndexedSpaces(spaces));
        ResetMap(mapSaved, !same);
        if (target is not null) SelectMapShape(target.ShapeId, true);
        else if (keep is { Count: > 0 }) SelectMapShapes(keep);
        else SelectMapSpace();
    }

    private void ResetMap(MapSnapshot? source, bool resetView)
    {
        ResetAutoSave();
        mapSource = source;
        mapName = source?.Document.InternalNameRaw ?? "";
        mapContent = source?.Version.Content ?? new(1000, 700, []);
        mapHistory = new(mapContent.CanvasWidth, mapContent.CanvasHeight, mapContent.Shapes, mapContent.Markers);
        mapPending = false;
        mapAction = MapAction.Draft;
        mapSelection = null;
        mapSelected = [];
        mapMarkerId = null;
        mapEditVertices = false;
        mapDrag = null;
        CancelMapTool();
        if (resetView)
        {
            mapInspector = false;
            mapList = null;
            mapTab = 0;
            mapGrid = null;
            mapFrameShape = null;
            mapGridArea = null;
            mapStructures = false;
            mapNumbers = false;
            mapClipboard = [];
            mapPointer = null;
            mapInternalBackground = false;
            mapInternalZoom = false;
            mapLayer = mapContent.InternalBackground is not null ? 1 : 0;
            mapGuide = new();
            FitMap();
        }
        if (source?.Version.ActiveApprovalRevision is null || mapContent.VisitorBackgroundApprovalId is null)
            mapGuide = mapGuide with { Background = false };
    }

    private void DiscardMap()
    {
        ResetMap(mapSaved, true);
        SelectMapSpace();
    }

    private Dictionary<Guid, BurialSpaceListRow> IndexedSpaces(IEnumerable<BurialSpaceListRow> rows) =>
        rows.Where(s => s.Input.BurialSiteId == SiteId && !s.IsDeleted).ToDictionary(s => s.Id);

    private void RefreshMapLabels()
    {
        if (mapSource is not { } source || source.Document.BurialSiteId != SiteId) return;
        var items = IndexedSpaces(Spaces);
        if (catalog.Search.Length != 0)
            foreach (var pair in source.Spaces) items.TryAdd(pair.Key, pair.Value);
        mapSource = source with { Spaces = items };
        if (mapSaved?.Document.Id == source.Document.Id) mapSaved = mapSaved with { Spaces = items };
        InvalidateMap();
    }

    private void CreateMap()
    {
        if (SiteId is not { } site || !Allowed(Permission.EditDraftMap)) return;
        var document = new MapDocumentDetails(Guid.NewGuid(), 0, site, "新しい区画図", null, []);
        var version = new MapRevisionDetails(Guid.NewGuid(), 0, document.Id, 1,
            null, MapRevisionStatus.Draft, new(1000, 700, []), "");
        ResetMap(new(document, version, [], mapSource?.Spaces ?? IndexedSpaces(Spaces)), true);
        mapInspector = true;
        mapTab = 1;
        NotifyDraftChanged();
    }

    private void MapEdited()
    {
        if (MapPublished && mapSource is { } source && MapDirty)
        {
            var version = source.Version with
            {
                Id = Guid.NewGuid(), Revision = 0, Version = source.Document.Versions.Max(v => v.Version) + 1,
                BaseRevisionId = source.Version.Id, Status = MapRevisionStatus.Draft, ContentDigest = ""
            };
            if (version.ActiveApprovalRevision is null) mapContent = mapContent with { VisitorBackgroundApprovalId = null };
            ResetAutoSave();
            mapSource = source with { Version = version };
        }
        NotifyDraftChanged();
        Changed();
    }

    private object? MapAutoSaveTarget => MapEditable ? mapSource?.Version.Id : null;

    private Func<Guid, CancellationToken, Task<Action>>? CaptureMapAutoSave()
    {
        if (!MapEditable || !CanSaveMap || mapSource is not { Version.Status: MapRevisionStatus.Draft } source) return null;
        var (doc, version, _, _) = source;
        var name = mapName;
        var content = CurrentMap;
        return async (operationId, ct) =>
        {
            var request = new SaveMapDraft(operationId, doc.Id, doc.Revision, version.Id, version.Revision,
                doc.BurialSiteId, name, content, version.BaseRevisionId);
            var result = await Send(Permission.EditDraftMap, (bus, token) => bus.SendAsync(request, token), ct);
            if (result.DocumentId != doc.Id || result.RevisionId != version.Id) throw MapChanged();
            return () =>
            {
                if (mapSource?.Version.Id != version.Id || SiteId != doc.BurialSiteId) return;
                var summary = new MapRevisionSummary(version.Id, result.Revision, version.Version, version.Status);
                var updated = doc with
                {
                    Revision = result.DocumentRevision, InternalNameRaw = name,
                    Versions = (MapRevisionSummary[])[summary, .. doc.Versions.Where(v => v.Id != version.Id)]
                };
                mapDocuments = doc.Revision == 0 ? mapDocuments.Append(updated).ToArray() :
                    mapDocuments.Select(item => item.Id == doc.Id ? updated : item).ToArray();
                mapContent = mapContent with { Shapes = content.Shapes, Markers = content.Markers };
                var previous = version.Content;
                var changedBasis = content.CanvasWidth != previous.CanvasWidth || content.CanvasHeight != previous.CanvasHeight ||
                    content.InternalBackground != previous.InternalBackground;
                var linked = content.Shapes.Select(s => s.BurialSpaceId).OfType<Guid>().ToHashSet();
                mapSaved = mapSource = mapSource with
                {
                    Document = updated, Version = version with { Revision = result.Revision, Content = content },
                    Unverified = changedBasis ? content.Shapes.Select(s => s.ShapeId).ToHashSet() : mapSource.Unverified,
                    Diagnostics = mapSource.Diagnostics.Where(d =>
                        (d.ShapeId.HasValue || !d.BurialSpaceId.HasValue || !linked.Contains(d.BurialSpaceId.Value)) &&
                        (d.Code != "MissingOrCorruptAsset" || content.InternalBackground == previous.InternalBackground &&
                            content.VisitorBackground == previous.VisitorBackground)).ToArray()
                };
            };
        };
    }

    private async Task<bool> FlushMapBeforeCommandAsync(CancellationToken ct)
    {
        if (!AutoSaveActive || !MapDirty) return true;
        var version = mapSource?.Version.Id;
        if (!await FlushAutoSaveAsync()) return false;
        EnsureActive(ct);
        if (mapSource?.Version.Id != version || !MapEditable || MapDirty) throw MapChanged();
        return true;
    }

    private void RequestMapAction(MapAction action)
    {
        if (mapSource is not { } source || mapPending) return;
        var selected = mapSelected;
        var content = CurrentMap;
        var name = mapName;
        Run(async ct =>
        {
            if (source.Version.Id != mapSource?.Version.Id || !await FlushMapBeforeCommandAsync(ct)) return;
            EnsureActive(ct);
            if (source.Version.Id != mapSource?.Version.Id || selected != mapSelected || content != CurrentMap ||
                name != mapName || MapDirty) throw MapChanged();
            mapAction = action;
            CancelMapTool();
            try { await SaveMapAsync(ct); }
            finally { if (!mapPending) mapAction = MapAction.Draft; }
        });
    }

    private async Task SaveMapAsync(CancellationToken ct)
    {
        if (mapSource is not { } source || !CanSaveMap)
            throw new UseCaseException("MAP_SAVE_INVALID", "図面の名前と選択中の版を確認してください。");
        var (document, version, _, _) = source;
        var content = CurrentMap;
        var selected = mapSelected;
        var name = mapName;
        var action = mapAction;
        if (!mapPending)
        {
            if (action == MapAction.Approve)
                await ConfirmMapImageAsync(source, ct);
            else if (action is MapAction.ConfirmShape or MapAction.FlagShape && selected.Count > 1 &&
                !await Runtime.Interaction.ConfirmAsync(MapActionLabel,
                    $"「{mapName}」第{version.Version}版で選択した{selected.Count}区画すべてを「{MapActionLabel}」として記録します。", ct))
                return;
            else if (action is MapAction.Publish or MapAction.Revoke &&
                !await Runtime.Interaction.ConfirmAsync(MapActionLabel, action == MapAction.Publish
                    ? $"「{mapName}」を来訪者用の案内図に反映します。区域枠のラベルや背景に個人情報が含まれていないことを確認しましたか。"
                    : "この承認を共有する版でも背景付きの案内PDFを出力できなくなります。", ct))
                throw new UseCaseException("MAP_CANCELLED", "処理を中止しました。");
        }
        EnsureActive(ct);
        if (source != mapSource || name != mapName || selected != mapSelected || action != mapAction || content != CurrentMap) throw MapChanged();
        var operation = Operation((action, document.Id, document.Revision, version.Id, version.Revision, name, content, selected));
        var retry = mapPending;
        mapPending = true;
        try
        {
            switch (action)
            {
                case MapAction.Approve:
                    await Send(MapPermission, (bus, t) => bus.SendAsync(new ApproveVisitorBackground(operation, version.Id, version.Revision), t), ct);
                    break;
                case MapAction.Revoke:
                    var approval = content.VisitorBackgroundApprovalId ?? throw MapChanged();
                    var revision = version.ActiveApprovalRevision ?? throw MapChanged();
                    await Send(MapPermission, (bus, t) => bus.SendAsync(new RevokeVisitorBackground(operation, approval, revision), t), ct);
                    break;
                case MapAction.Publish:
                    await Send(MapPermission, (bus, t) => bus.SendAsync(new PublishMap(operation, version.Id, version.Revision), t), ct);
                    break;
                case MapAction.ConfirmShape or MapAction.FlagShape:
                    var result = action == MapAction.ConfirmShape ? VerificationStatus.Confirmed : VerificationStatus.NeedsReview;
                    await Send(MapPermission, (bus, t) => bus.SendAsync(new VerifyMapShapes(operation, version.Id, version.Revision,
                        selected.Order().ToArray(), result), t), ct);
                    break;
                default:
                    var draft = new SaveMapDraft(operation, document.Id, document.Revision, version.Id, version.Revision,
                        document.BurialSiteId, name, content, version.BaseRevisionId);
                    await Send(MapPermission, (bus, t) => bus.SendAsync(draft, t), ct);
                    break;
            }
        }
        catch (UseCaseException) when (!retry)
        {
            mapPending = false;
            throw;
        }
        await ReadMapAsync(document.Id, version.Id, ct);
        SelectMapShapes(selected);
        Status = action switch
        {
            MapAction.Publish => "区画図を公開しました。",
            MapAction.Approve => "来訪者用背景を承認しました。",
            MapAction.Revoke => "背景の承認を取り消しました。",
            MapAction.Draft => "下書きを保存しました。",
            _ => $"{selected.Count}件の図形の照合結果を保存しました。"
        };
    }

    private string MapActionLabel => mapPending ? "保存結果を再確認" : mapAction switch
    {
        MapAction.ConfirmShape => mapSelected.Count > 1 ? $"{mapSelected.Count}件を照合済みにする" : "照合済みにする",
        MapAction.FlagShape => mapSelected.Count > 1 ? $"{mapSelected.Count}件を要確認に戻す" : "要確認に戻す",
        MapAction.Approve => "原寸を確認して承認",
        MapAction.Revoke => "背景の承認を取り消す",
        MapAction.Publish => "来訪者用案内図を更新",
        _ => "下書きを保存"
    };

    private void EscapeMap()
    {
        if (mapDrag is not null || mapTool != MapTool.Select || mapSwapSource.HasValue)
        {
            mapDrag = null;
            mapCanvas?.ReleasePointerCaptures();
            CancelMapTool();
        }
        else if (mapInspector) HideMapInspector();
        else SelectMapShape(null);
        Changed();
        InvalidateMap();
    }
}
