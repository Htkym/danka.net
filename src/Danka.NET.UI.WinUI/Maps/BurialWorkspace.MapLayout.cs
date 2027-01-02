using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Text;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private sealed record GridInput(Guid Scope, string Rows, string Columns, bool RightToLeft, bool Link, string Prefix, string First, string Digits);
    private GridInput? mapGrid;
    private Guid? mapFrameShape;
    private MapRectangle? mapGridArea;
    private int layoutTab;
    private Guid? mapMarkerId;
    private FacilityKind markerKind;
    private MapMarkerDraft? MapMarker => mapHistory.Markers.FirstOrDefault(marker => marker.Id == mapMarkerId);

    private Element MapLayoutPanel() => VStack(12,
        Switcher("MapLayoutTools", ["マス目", "目印"], layoutTab, index =>
        {
            layoutTab = index;
            CancelMapTool();
            Changed();
        }),
        layoutTab == 0 ? MapGridPanel() : FacilityPanel());

    private void OpenGrid(MapShapeDraft? selected = null, MapRectangle? area = null)
    {
        if (!MapEditable) return;
        mapFrameShape = selected?.Role == MapShapeRole.Structure ? selected.ShapeId : null;
        mapGridArea = area;
        mapGrid = InitialGrid();
        mapInspector = true;
        layoutTab = 0;
        SelectMapTab(4);
    }

    private GridInput InitialGrid()
    {
        var scope = ShapeIndex.Find(mapFrameShape)?.LocationNodeId ?? catalog.Scope ?? catalog.Site!.RootNodeId;
        if (lastScope != scope || lastSeries is null)
        {
            var count = mapSource!.Spaces.Values.Count(s => s.Input.NumberingScopeNodeId == scope);
            return new(scope, "3", "8", false, CanEdit, "", (count + 1).ToString(), "2");
        }
        var rows = (int)Math.Sqrt(lastSeries.Count);
        while (lastSeries.Count % rows != 0) rows--;
        return new(scope, rows.ToString(), (lastSeries.Count / rows).ToString(), false, CanEdit,
            lastSeries.Prefix, lastSeries.First.ToString(), lastSeries.Digits.ToString());
    }

    private Element MapGridPanel()
    {
        if (!MapEditable) return Badge("マス目を作成できません。", true);
        var grid = mapGrid ??= InitialGrid();
        void EditGrid(Func<GridInput, GridInput> edit)
        {
            if (mapGrid is null || Busy || !MapEditable) return;
            mapGrid = edit(mapGrid);
            DetailChanged();
        }
        return VStack(12,
            Label(mapFrameShape.HasValue ? "選んだ枠の内側に配置" : mapGridArea.HasValue ? "指定した範囲に配置" : "図面全体に配置", 16, true),
            Btn("MapGridDraw", "ドラッグで範囲を指定", () => StartMapTool(MapTool.Grid)),
            HStack(8,
                Field("MapGridColumns", "横の数（列）", grid.Columns, v => EditGrid(g => g with { Columns = v }), japanese: false).Width(132),
                Field("MapGridRows", "縦の数（行・段）", grid.Rows, v => EditGrid(g => g with { Rows = v }), japanese: false).Width(132)),
            Choice("MapGridDirection", "番号の向き", new[] { false, true }, grid.RightToLeft,
                rtl => rtl ? "右上から左へ" : "左上から右へ", rtl => EditGrid(g => g with { RightToLeft = rtl })),
            Field("MapGridPrefix", "番号の前に付ける文字", grid.Prefix, v => EditGrid(g => g with { Prefix = v })),
            HStack(8,
                Field("MapGridFirst", "開始番号", grid.First, v => EditGrid(g => g with { First = v }), japanese: false).Width(132),
                Field("MapGridDigits", "最小桁数", grid.Digits, v => EditGrid(g => g with { Digits = v }), japanese: false).Width(132)),
            Check("MapGridLink", "台帳にも自動登録する", grid.Link, v => EditGrid(g => g with { Link = v }), CanEdit),
            grid.Link ? Choice("MapGridScope", "登録する場所", catalog.Tree.Nodes.Select(n => n.Id).ToArray(), grid.Scope,
                catalog.Tree.Path, id => EditGrid(g => g with { Scope = id })) : null,
            Btn("MapGridPlace", "マス目をまとめて作る", () => Run(PlaceGridAsync), mapHistory.Current.Count < 1000, true));
    }

    private async Task PlaceGridAsync(CancellationToken token)
    {
        if (!await FlushMapBeforeCommandAsync(token)) return;
        if (!MapEditable || mapGrid is not { } input || mapSource is not { } source || SiteId is not { } site) throw MapChanged();
        var current = CurrentMap;
        var rows = BurialForm.Series.Number(input.Rows);
        var columns = BurialForm.Series.Number(input.Columns);
        if (rows < 1 || columns < 1 || (long)rows * columns > 1000 - current.Shapes.Count)
            throw new UseCaseException("MAP_GRID_INVALID", "横と縦の数を1以上で指定してください。図形の上限は合計1,000件です。");
        var frame = ShapeIndex.Find(mapFrameShape);
        if (mapFrameShape.HasValue && frame is null) throw MapChanged();
        var area = mapGridArea ?? frame?.Bounds ?? new(0, 0, current.CanvasWidth, current.CanvasHeight);
        var angle = frame?.RotationDegrees ?? 0;
        if (frame?.Polygon is not null)
        {
            area = frame.Bounds.LabelBounds(angle, frame.Polygon);
            angle = 0;
        }
        var series = new BurialSeries(input.Prefix, BurialForm.Series.Number(input.First), BurialForm.Series.Number(input.Digits), rows * columns);
        var codes = series.Codes();
        var draft = new MapEditHistory(current.CanvasWidth, current.CanvasHeight, current.Shapes);
        try { draft.AddGrid(rows, columns, area, null, input.RightToLeft, angle, input.Link ? null : codes); }
        catch (DomainValidationException) { throw new UseCaseException("MAP_GRID_SIZE", "マス目が収まりません。範囲や枠の向きを確認してください。"); }
        Guid[]? ids = null;
        if (input.Link)
        {
            var available = source.Spaces.Values.Where(s => s.Input.NumberingScopeNodeId == input.Scope)
                .ToDictionary(s => SearchText.Identity(s.Input.CodeRaw), s => s.Id);
            if (codes.Any(code => available.ContainsKey(SearchText.Identity(code))))
                ids = series.Resolve(source.Spaces.Values.ToArray(), site, input.Scope);
            else
            {
                if (!CanEdit || !await Runtime.Interaction.ConfirmAsync("台帳にも登録する",
                    $"{catalog.Tree.Path(input.Scope)} に {codes[0]} ～ {codes[^1]} の{rows * columns}件を登録します。図面から外しても台帳には残ります。", token)) return;
                EnsureActive(token);
                if (source != mapSource || SiteId != site || CurrentMap != current || mapGrid != input) throw MapChanged();
                ids = await RegisterMapSlotsAsync(series, input.Scope, token);
                EnsureActive(token);
                if (!MapEditable || mapSource?.Version.Id != source.Version.Id || SiteId != site || CurrentMap != current || mapGrid != input) throw MapChanged();
                RefreshMapLabels();
            }
            var linked = current.Shapes.Select(s => s.BurialSpaceId).OfType<Guid>().ToHashSet();
            if (ids.Any(linked.Contains)) throw new UseCaseException("MAP_SPACE_LINKED", "図面に配置済みの区画があります。番号範囲を確認してください。");
        }
        var cells = draft.Current.Skip(current.Shapes.Count).Select((s, index) => s with { BurialSpaceId = ids?[index] }).ToArray();
        mapHistory.Apply(mapHistory.Current.Concat(cells));
        mapStructures = false;
        SelectMapShapes(cells.Select(s => s.ShapeId));
        mapTab = 0;
        mapGrid = null;
        mapFrameShape = null;
        mapGridArea = null;
        Status = $"{rows * columns}件を配置しました。";
        MapEdited();
    }

    private Element FacilityPanel()
    {
        var markers = mapHistory.Markers;
        var selected = MapMarker ?? markers.FirstOrDefault();
        return VStack(12,
            MapEditable ? Choice("MapFacilityKind", "目印の種類", Enum.GetValues<FacilityKind>(), markerKind, FacilityMarker.Label,
                kind => { markerKind = kind; DetailChanged(); }) : null,
            MapEditable ? Btn("MapFacilityPlace", "図面をクリックして配置", () =>
            {
                mapStructures = true;
                SelectMapShape(null);
                StartMapTool(MapTool.Facility);
            }, markers.Count < 1000) : null,
            selected is null ? Label("目印は未配置です。") : VStack(12,
                Choice("MapFacilitySelection", $"配置済みの目印（{markers.Count}件）", markers, selected,
                    item => item.LabelRaw ?? FacilityMarker.Label(item.Kind),
                    item => { SelectMarker(item); Changed(); }),
                MapNumbers(HStack(8,
                    MapNumber("MapFacilityX", "横位置", selected.Position.X, x => MoveFacility(selected.Id, p => p with { X = x }), MapEditable && mapStructures),
                    MapNumber("MapFacilityY", "縦位置", selected.Position.Y, y => MoveFacility(selected.Id, p => p with { Y = y }), MapEditable && mapStructures))),
                MapEditable && mapStructures ? Btn("MapFacilityDelete", "この目印を削除", () => DeleteMarker(selected.Id)) : null));
    }

    private void SelectMarker(MapMarkerDraft marker)
    {
        mapStructures = true;
        SelectMapShape(null);
        mapMarkerId = marker.Id;
    }

    private void DeleteMarker(Guid id)
    {
        if (!MapEditable || !mapStructures) return;
        mapHistory.ApplyMarkers(mapHistory.Markers.Where(item => item.Id != id));
        mapMarkerId = null;
        MapEdited();
    }

    private void MoveFacility(Guid id, Func<MapPoint, MapPoint> edit)
    {
        if (mapHistory.Markers.FirstOrDefault(m => m.Id == id) is { } marker)
            ChangeMarker(marker with { Position = edit(marker.Position) });
    }

    private void ChangeMarker(MapMarkerDraft marker)
    {
        if (!MapEditable || !mapStructures) return;
        try
        {
            mapHistory.ApplyMarkers(mapHistory.Markers.Select(item => item.Id == marker.Id ? marker : item));
            Error = "";
            MapEdited();
        }
        catch (DomainValidationException) { Error = "目印を図面の内側に配置してください。"; Changed(); }
    }

    private void PlaceFacility(MapPoint position, string? label = null)
    {
        if (!MapEditable || mapHistory.Markers.Count >= 1000) return;
        var added = new MapMarkerDraft(Guid.NewGuid(), markerKind, position, label);
        mapHistory.ApplyMarkers(mapHistory.Markers.Append(added));
        SelectMarker(added);
        if (mapTool == MapTool.Facility)
        {
            mapInspector = true;
            mapTab = 4;
            layoutTab = 1;
        }
        CancelMapTool();
        Error = "";
        MapEdited();
    }
}
