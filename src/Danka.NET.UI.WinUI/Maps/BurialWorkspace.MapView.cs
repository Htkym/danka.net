using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Maps;
using static Microsoft.UI.Reactor.GridSize;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private bool mapInternalBackground;
    private bool mapInternalZoom;
    private bool mapNumbers;

    private Element MapWin2DWorkspace(Element? leftTable)
    {
        Element NewDocument() => Btn("MapNewDocument", "新しい区画図", () => Close(CreateMap),
            Allowed(Permission.EditDraftMap) && SiteId.HasValue, true);
        if (mapSource is not { } source || source.Document.BurialSiteId != SiteId)
        {
            var empty = SiteId is null ? Empty("施設を選択してください。")
                : Empty("この施設には区画図がありません。", Allowed(Permission.EditDraftMap) ? NewDocument() : null);
            return WithTree(MapComparison(leftTable, empty));
        }
        var (doc, version, diagnostics, _) = source;
        var docs = doc.Revision == 0 ? mapDocuments.Append(doc).ToArray() : mapDocuments;
        var versions = version.Revision == 0
            ? doc.Versions.Prepend(new(version.Id, 0, version.Version, MapRevisionStatus.Draft)).ToArray() : doc.Versions;
        var current = versions.Single(v => v.Id == version.Id);
        var unverified = mapHistory.Current.Where(s => s.BurialSpaceId.HasValue && !MapConfirmed(s)).Select(s => s.ShapeId).ToArray();
        var unlinked = mapHistory.Current.Where(s => s.Role == MapShapeRole.Slot && !s.BurialSpaceId.HasValue).Select(s => s.ShapeId).ToArray();
        var buttons = new List<Element>();
        if (MapEditable)
        {
            buttons.Add(Switcher("MapMode", ["区画・位牌を編集", "墓地・施設の枠を編集"], mapStructures ? 1 : 0,
                i => SetMapMode(i == 1)));
            buttons.Add(Btn("MapPaletteToggle", ShowMapPalette ? "パレットを隠す" : "配置パレット", () =>
            {
                mapPaletteVisible = !ShowMapPalette;
                if (mapPaletteVisible && Narrow) mapInspector = false;
                Changed();
            }));
        }
        buttons.AddRange((Element[])[
            Choice("MapDocument", "区画図", docs, doc, d => d.InternalNameRaw,
                d => { if (d.Id != doc.Id) Navigate(ct => ReadMapAsync(d.Id, null, ct)); }).Header("").Width(164).ToolTip("区画図"),
            Choice("MapVersion", "版", versions, current, MapVersionName,
                v => { if (v.Id != version.Id) Navigate(ct => ReadMapAsync(doc.Id, v.Id, ct)); }).Header("").Width(152).ToolTip("版"),
            Btn("MapNeedsReview", $"⚠ 未確認 {unverified.Length}", () => JumpMapIssue(unverified), unverified.Length > 0),
            Btn("MapUnlinked", $"◇ 区画未設定 {unlinked.Length}", () => JumpMapIssue(unlinked), unlinked.Length > 0),
            Btn("MapInspector", mapInspector ? "図面を広げる" : "詳細", () =>
            {
                if (mapInspector) HideMapInspector();
                else { mapInspector = true; Changed(); }
            })
        ]);
        if (MapEditable)
        {
            buttons.Add(Btn("MapAddShape", mapStructures ? "＋ 外枠" : "＋ 図形", AddMapShape, mapHistory.Current.Count < 1000));
            buttons.Add(Btn("MapUndo", "↶", () => MoveMapHistory(false), mapHistory.CanUndo).AutomationName("元に戻す").ToolTip("元に戻す"));
            buttons.Add(Btn("MapRedo", "↷", () => MoveMapHistory(true), mapHistory.CanRedo).AutomationName("やり直す").ToolTip("やり直す"));
        }
        if (MapPublished) buttons.Add(Label("公開済み", 12, true).AutomationId("MapPublishedState").AutomationName("公開済み"));
        if (version.Status == MapRevisionStatus.Draft && Allowed(Permission.EditDraftMap))
        {
            if (AutoSaveActive)
            {
                if (!mapInspector) buttons.Add(AutoSaveBar());
            }
            else buttons.Add(Btn("MapSave", mapPending ? "再試行" : MapActionLabel, Save, CanSaveMap, MapDirty));
            if (Allowed(Permission.PublishMap))
                buttons.Add(Btn("MapPublish", "来訪者用案内図を更新", () => RequestMapAction(MapAction.Publish),
                    !mapPending && (!MapDirty || AutoSaveActive && CanSaveMap) && !diagnostics.Any(d => d.Code == "MissingOrCorruptAsset")));
        }
        else if (Allowed(Permission.EditDraftMap) && versions.Any(v => v.Status == MapRevisionStatus.Draft))
            buttons.Add(Btn("MapContinueDraft", "編集中の図面を開く", () => Navigate(ct => ReadMapAsync(doc.Id, null, ct))));
        buttons.Add(Btn("MapHelp", "キー操作", ShowMapHelp).ToolTip(MapKeys));
        var main = WithTree(MapComparison(leftTable, Grid([Px(ShowMapPalette ? 220 : 0), Star()], [Star()],
            ShowMapPalette ? PlacementPalette() : null, MapSurface().Grid(column: 1))));
        return WithToolbar(Toolbar([.. buttons]), Split(main, mapInspector ? () => Inspector(current) : null));
    }

    private Element Inspector(MapRevisionSummary current)
    {
        var inspector = VStack(12,
            mapAction != MapAction.Draft || mapPending ? Badge(MapActionLabel, true) : null,
            MapSectionTabs(),
            mapTab switch
            {
                1 => MapDocumentPanel(mapSource!),
                2 => MapBackgroundPanel(),
                3 => MapGuidePanel(),
                4 => MapLayoutPanel(),
                _ => MapShapePanel()
            });
        return Detail(MapVersionName(current), inspector, HideMapInspector, MapActionLabel);
    }

    private Element MapSectionTabs()
    {
        string[] names = ["図形", "図面", "背景", "案内PDF", "配置"];
        return Toolbar(names.Select((label, i) =>
            Btn("MapSections" + i, label, () => SelectMapTab(i), primary: i == mapTab)
                .AutomationName(i == mapTab ? label + "（選択中）" : label)).ToArray());
    }

    private void HideMapInspector()
    {
        mapInspector = false;
        mapList = null;
        Changed();
    }

    private Element MapComparison(Element? leftTable, Element right) => leftTable is null ? right :
        Stacked ? Grid([Star()], [Star(2), Star(3)], leftTable.Margin(bottom: 8), right.Grid(row: 1)) :
            Grid([Star(2), Star(3)], [Star()], leftTable.Margin(0, 0, 8, 0), right.Grid(column: 1));

    private static string MapVersionName(MapRevisionSummary version) =>
        $"第{version.Version}版・" + (version.Status switch
        {
            MapRevisionStatus.Published => "公開済み",
            MapRevisionStatus.Draft => "下書き",
            _ => "過去版"
        });

    private void SelectMapTab(int tab)
    {
        CancelMapTool();
        mapTab = tab;
        if (tab == 3) mapLayer = mapGuide.Background ? 2 : 0;
        Changed();
    }

    private void JumpMapIssue(Guid[] ids)
    {
        if (ids.Length == 0 || mapPending || mapAction != MapAction.Draft) return;
        var index = mapSelection is { } selected ? Array.IndexOf(ids, selected) : -1;
        mapStructures = false;
        SelectMapShape(ids[(index + 1) % ids.Length], true);
        mapTab = 0;
        mapInspector = true;
        Changed();
    }

    private Element MapDocumentPanel(MapSnapshot source)
    {
        var issues = source.Diagnostics.Where(d => d.ShapeId is null).ToArray();
        return VStack(12,
            Field("MapName", "図面の名前", mapName, value => { if (MapEditable && !Busy) { mapName = value; MapEdited(); } }, MapEditable),
            MapNumbers(HStack(8,
                MapNumber("MapWidth", "図面の幅", mapContent.CanvasWidth, width => ResizeMap(width, mapContent.CanvasHeight)),
                MapNumber("MapHeight", "図面の高さ", mapContent.CanvasHeight, height => ResizeMap(mapContent.CanvasWidth, height)))),
            Allowed(Permission.EditDraftMap) ? Btn("MapNewDocument", "新しい区画図", () => Close(CreateMap)) : null,
            MapEditable ? Btn("MapLayoutOpen", "マス目をまとめて作る", () => OpenGrid()) : null,
            Allowed(Permission.ExportInternalMap) ? InternalMapOptions(source) : null,
            Label("保存済みの版の診断", 16, true),
            source.Version.Revision == 0 ? Label("保存後に区画と素材を診断します。") :
            issues.Length == 0 ? Badge("図形以外の問題なし") :
                VirtualList(issues.Length, i =>
                {
                    var issue = issues[i];
                    return issue.BurialSpaceId is { } id
                        ? Btn($"MapDiagnostic_{i}", $"{MapCode(id)}　{issue.Message}", () =>
                        {
                            SelectedSpaceId = id;
                            SelectMapSpace();
                            Changed();
                        })
                        : Badge(issue.Message, true);
                }, itemHeight: 40).Height(160));
    }

    private Element MapNumbers(params Element?[] fields) =>
        VStack(6, Btn("MapNumbers", mapNumbers ? "数値で微調整 ▾" : "数値で微調整 ▸", () =>
        {
            mapNumbers = !mapNumbers;
            DetailChanged();
        }).SubtleButton(), mapNumbers ? VStack(8, fields) : null);

    private Element InternalMapOptions(MapSnapshot source)
    {
        var focus = MapShape?.ShapeId;
        var zoom = mapInternalZoom && focus.HasValue;
        var background = mapInternalBackground && mapContent.InternalBackground is not null;
        return VStack(8,
            Check("MapInternalZoom", "選択した区画の周辺を拡大", zoom, value => { mapInternalZoom = value; DetailChanged(); }, focus.HasValue),
            Check("MapInternalBackground", "内部用の背景を含める", background, value =>
            {
                mapInternalBackground = value;
                DetailChanged();
            }, mapContent.InternalBackground is not null),
            Btn("ExportInternalMap", "寺務内部用の区画図PDF…", () => Run(ct =>
                ExportReportAsync(new ReportSelection.InternalMap(source.Version.Id, source.Version.Revision, zoom ? focus : null, background),
                    "内部用区画図", background ? "図面名、区画番号、内部用の背景を含みます。来訪者には渡さないでください。"
                        : "図面名と区画番号を含みます。来訪者には渡さないでください。",
                    () => source == mapSource && focus == MapShape?.ShapeId && !MapDirty &&
                        zoom == (mapInternalZoom && focus.HasValue) && background == (mapInternalBackground && mapContent.InternalBackground is not null), ct)),
                source.Version is { Revision: > 0, Status: MapRevisionStatus.Published or MapRevisionStatus.Draft }
                    && !MapDirty && mapHistory.Current.Count > 0));
    }

    private Element MapShapePanel()
    {
        var rows = mapHistory.Current;
        var active = MapShape;
        return VStack(12,
            Label($"図形　{rows.Count:N0} 件", 16, true),
            MapEditable ? Toolbar(
                Btn("MapGridOpen", "マス目をまとめて作る", () => OpenGrid(active)),
                Btn("MapRangeSelect", "範囲選択", () => StartMapTool(MapTool.Range), rows.Count > 0),
                Btn("MapSelectAll", "すべて選択", SelectAllShapes, rows.Count > 0)) : null,
            mapSelected.Count > 1 ? SelectionPanel() : null,
            rows.Count == 0 ? Label("「＋ 図形」で区画を配置できます。") :
                VirtualList(rows.Count, i =>
                {
                    var shape = rows[i];
                    var label = $"{MapMark(shape)}　{MapLabel(mapSource!, catalog, shape) ?? $"図形 {i + 1}"}　{MapStatus(shape)}";
                    return Btn($"MapShape_{shape.ShapeId:N}", label, () =>
                    {
                        if (MapEditable && MapKeyHeld(Windows.System.VirtualKey.Control)) ToggleShape(shape.ShapeId);
                        else
                        {
                            if (shape.Role != MapShapeRole.Annotation) mapStructures = shape.Role == MapShapeRole.Structure;
                            SelectMapShape(shape.ShapeId, true);
                        }
                        Changed();
                    }, mapAction == MapAction.Draft && !mapPending, mapSelected.Contains(shape.ShapeId))
                        .AutomationName(label)
                        .OnKeyDown((sender, args) => MapKeyDown(args, shape.ShapeId));
                }, i => rows[i].ShapeId.ToString("N"), itemHeight: 40, @ref: reference => mapList = reference)
                    .Height(Math.Min(160, rows.Count * 40)),
            active is not null && mapSelected.Count == 1 ? MapShapeDetails(active) : null);
    }

    private Element MapShapeDetails(MapShapeDraft shape)
    {
        var box = shape.Bounds;
        var id = shape.ShapeId;
        void UpdateBounds(Func<MapRectangle, MapRectangle> update)
        {
            if (MapShape is { } current && current.ShapeId == id) ChangeMapBounds(id, update(current.Bounds));
        }

        var selected = SelectedSpaceId;
        var editable = MapEditable && IsMapTarget(shape);
        var slot = editable && shape.Role == MapShapeRole.Slot;
        return VStack(12,
            Badge($"{MapLabel(mapSource!, catalog, shape) ?? "図形"}　{MapStatus(shape)}", shape.Role == MapShapeRole.Slot && !MapConfirmed(shape)),
            editable ? Btn("MapEditLabel", "ラベルを編集 (F2)", EditMapLabel) : null,
            shape.Role == MapShapeRole.Structure && MapEditable ? Toolbar(
                Btn("MapLock", shape.IsLocked ? "固定を解除" : "枠を固定する", () => ToggleLock(shape)),
                Btn("MapFillFrame", "この枠にマス目を作る", () => OpenGrid(shape))) : null,
            editable && shape.Role == MapShapeRole.Structure ?
                Choice("MapLocation", "区域・棚", catalog.Tree.Nodes.Select(n => (Guid?)n.Id).Prepend(null).ToArray(), shape.LocationNodeId,
                    location => location is { } key ? catalog.Tree.Path(key) : "指定なし",
                    location => { if (MapShape == shape) ChangeMapShape(shape with { LocationNodeId = location }); }) : null,
            !MapDirty && mapSource is { } source
                ? VStack(4, source.Diagnostics.Where(d => d.ShapeId == id).Select(d => Label(d.Message, 12).WithKey(d.Code)).ToArray())
                : null,
            slot && shape.BurialSpaceId is null && selected is { } spaceId
                ? Btn("MapLinkSelected", $"区画 {MapCode(spaceId)} と結び付ける", () => LinkMapSpace(id, spaceId))
                : null,
            slot ? EntityLookupPicker("MapSpace", "区画を結び付ける", LookupKindTarget.Space, hit => LinkMapSpace(id, hit.Id)).WithKey(id.ToString("N")) : null,
            slot && shape.BurialSpaceId.HasValue ? Btn("MapUnlink", "区画との結び付けを解除", () =>
            {
                if (MapShape is { } current && current.ShapeId == id) ChangeMapShape(current with { BurialSpaceId = null });
            }) : null,
            slot && shape.BurialSpaceId.HasValue && mapSource!.Version.Status == MapRevisionStatus.Draft && !MapDirty ? Toolbar(
                Btn("MapVerify", "照合済みにする…", () => RequestMapAction(MapAction.ConfirmShape)),
                Btn("MapFlag", "要確認に戻す…", () => RequestMapAction(MapAction.FlagShape))) : null,
            editable || !MapEditable ? MapNumbers(
            HStack(8,
                MapNumber("MapShapeX", "左", box.X, x => UpdateBounds(current => current with { X = x })),
                MapNumber("MapShapeY", "上", box.Y, y => UpdateBounds(current => current with { Y = y }))),
            HStack(8,
                MapNumber("MapShapeWidth", "幅", box.Width, w => UpdateBounds(current => current with { Width = w })),
                MapNumber("MapShapeHeight", "高さ", box.Height, h => UpdateBounds(current => current with { Height = h }))),
            ContourPanel(shape)) : null,
            editable ? Toolbar(
                Btn("MapDuplicate", "複製", DuplicateSelection, mapHistory.Current.Count < 1000).ToolTip("複製 (Ctrl+D)"),
                Btn("MapDelete", "図形を削除", RemoveSelection).ToolTip("削除 (Delete)")) : null,
            editable ? Label("矢印キーで移動、Ctrl＋Shift＋矢印で大きさを変更", 12) : null);
    }

    private Element MapNumber(string id, string label, double value, Action<double> change, bool? enabled = null) =>
        NumberBox(value, next =>
        {
            if (Busy || !double.IsFinite(next)) return;
            change(next);
            Changed();
        }, label).Width(132).AutomationId(id).AutomationName(label).IsEnabled(enabled ?? MapEditable).WithKey(id);

    private string? MapCode(Guid? id) => MapCode(mapSource, catalog, id);

    private static string? MapCode(MapSnapshot? source, Catalog catalog, Guid? id) => id is not { } space ? null :
        source?.Spaces.GetValueOrDefault(space)?.Input.CodeRaw ?? catalog.Spaces.FirstOrDefault(s => s.Id == space)?.Input.CodeRaw ?? "区画を要確認";

    private static string? MapLabel(MapSnapshot source, Catalog catalog, MapShapeDraft shape)
    {
        if (!string.IsNullOrWhiteSpace(shape.LabelRaw)) return shape.LabelRaw;
        if (shape.Role == MapShapeRole.Structure) return catalog.Tree.Find(shape.LocationNodeId)?.NameRaw;
        if (shape.BurialSpaceId is not { } id) return null;
        if (!source.Spaces.TryGetValue(id, out var space)) return MapCode(source, catalog, id);
        if (string.IsNullOrWhiteSpace(space.CurrentHolders)) return space.Input.CodeRaw;
        return space.Input.Kind == BurialSpaceKind.MemorialTabletSlot ? space.CurrentHolders :
            $"{space.Input.CodeRaw}\n{space.CurrentHolders}";
    }

    private bool MapConfirmed(MapShapeDraft shape) => mapSource is { } source && MapConfirmed(source, mapContent, shape);

    private static bool MapConfirmed(MapSnapshot source, MapDraftInput content, MapShapeDraft shape) =>
        shape.VerificationRecordId.HasValue && shape.BurialSpaceId.HasValue &&
        source.Version.Content.CanvasWidth == content.CanvasWidth && source.Version.Content.CanvasHeight == content.CanvasHeight &&
        source.Version.Content.InternalBackground == content.InternalBackground &&
        !source.Unverified.Contains(shape.ShapeId);

    private string MapStatus(MapShapeDraft shape) => shape.Role == MapShapeRole.Structure ? shape.IsLocked ? "固定済みの枠" : "外枠" :
        shape.Role == MapShapeRole.Annotation ? "文字ラベル" : shape.BurialSpaceId is null ? "区画未設定" : MapConfirmed(shape) ? "確認済み" : "要確認";
    private string MapMark(MapShapeDraft shape) => shape.Role != MapShapeRole.Slot ? "" : shape.BurialSpaceId is null ? "◇" : MapConfirmed(shape) ? "✓" : "!";

    private void SelectMapSpace()
    {
        var shape = SelectedSpaceId is { } space ? mapHistory.Current.FirstOrDefault(s => s.BurialSpaceId == space) : null;
        SelectMapShape(shape?.ShapeId, shape is not null);
    }

    private void SelectMapShape(Guid? id, bool focus = false)
    {
        if (id != mapSelection)
        {
            mapEditVertices = false;
            mapVertex = 0;
        }
        mapMarkerId = null;
        mapSelection = id;
        if (MapShape is not { } selected) { mapSelection = null; mapSelected = []; return; }
        mapSelected = [selected.ShapeId];
        if (selected.BurialSpaceId is { } linked) SelectedSpaceId = linked;
        if (focus) FocusMapShape(selected.VisualBounds());
        if (focus && mapInspector && mapTab == 0 && mapList is not null)
            mapList.ScrollToIndex(mapHistory.Current.TakeWhile(s => s.ShapeId != id).Count());
    }

    private void LinkMapSpace(Guid shapeId, Guid spaceId) => Run(async ct =>
    {
        if (!MapEditable || MapShape is not { Role: MapShapeRole.Slot } shape || shape.ShapeId != shapeId) return;
        if (!await FlushMapBeforeCommandAsync(ct)) return;
        var source = mapSource ?? throw MapChanged();
        var space = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetBurialSpace(spaceId), token), ct);
        if (shape != MapShape || mapSource != source || !MapEditable) throw MapChanged();
        if (space is null || space.IsDeleted || space.Input.BurialSiteId != source.Document.BurialSiteId)
            throw new UseCaseException("MAP_SPACE_INVALID", "現在の施設で有効な区画を選択してください。");
        if (mapHistory.Current.Any(s => s.BurialSpaceId == spaceId && s.ShapeId != shapeId))
            throw new UseCaseException("MAP_SPACE_LINKED", "この区画は別の図形と結び付いています。");
        if (!source.Spaces.ContainsKey(spaceId))
            mapSource = source with { Spaces = new Dictionary<Guid, BurialSpaceListRow>(source.Spaces)
                { [spaceId] = new(spaceId, false, space.Input, "") } };
        ChangeMapShape(shape with { BurialSpaceId = spaceId });
    });

    private void AddMapShape()
    {
        if (!MapEditable || mapHistory.Current.Count >= 1000) return;
        mapTab = 0;
        mapInspector = true;
        PlaceMapShape(mapStructures ? Preset.Frame : Preset.Empty, MapWorld(mapSize / 2));
    }

    private void MoveMapHistory(bool redo)
    {
        if (!MapEditable || !(redo ? mapHistory.Redo() : mapHistory.Undo())) return;
        SelectMapShapes(mapSelected);
        MapEdited();
    }

    private void ChangeMapBounds(Guid id, MapRectangle box)
    {
        if (MapShape is not { } shape || id != shape.ShapeId) return;
        ChangeMapShape(shape with { Bounds = box });
    }

    private void ChangeMapShape(MapShapeDraft shape)
    {
        if (!MapEditable || shape.ShapeId != mapSelection || MapShape is not { } current || !IsMapTarget(current)) return;
        if (!shape.Bounds.Fits(mapContent.CanvasWidth, mapContent.CanvasHeight, shape.RotationDegrees, shape.Polygon))
        {
            Error = "図形が図面の内側に収まる位置・大きさ・角度を入力してください。";
            Changed();
            return;
        }
        mapHistory.Apply(mapHistory.Current.Select(s => s.ShapeId == shape.ShapeId ? shape : s));
        SelectMapShape(shape.ShapeId);
        Error = "";
        MapEdited();
    }

    private void ResizeMap(double width, double height)
    {
        if (!MapEditable || width == mapContent.CanvasWidth && height == mapContent.CanvasHeight) return;
        if (width <= 0 || height <= 0 || !float.IsFinite((float)(width * 64)) || !float.IsFinite((float)(height * 64)) ||
            mapHistory.Current.Any(s => !s.Bounds.Fits(width, height, s.RotationDegrees, s.Polygon)) ||
            mapHistory.Markers.Any(marker => marker.Position.X > width || marker.Position.Y > height))
        {
            Error = "図面の幅と高さは、すべての図形と施設が収まる正の値にしてください。";
            return;
        }
        mapHistory = new(width, height, mapHistory.Current, mapHistory.Markers);
        mapContent = mapContent with { CanvasWidth = width, CanvasHeight = height, VisitorBackgroundApprovalId = null };
        mapGuide = new();
        FitMap();
        Error = "";
        MapEdited();
    }
}
