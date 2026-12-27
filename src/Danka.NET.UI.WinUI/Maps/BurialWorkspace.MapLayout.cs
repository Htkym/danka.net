using System.Globalization;
using System.Text;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Maps;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private sealed record GridInput(Guid Scope, string Rows, string Columns, string Gap, bool Link, string Prefix, string First, string Digits);
    private GridInput? mapGrid;
    private int layoutTab;
    private Guid? mapMarkerId;
    private FacilityKind markerKind;

    private Element MapLayoutPanel() => VStack(12,
        Switcher("MapLayoutTools", ["格子", "施設"], layoutTab, index =>
        {
            layoutTab = index;
            mapTool = MapTool.Select;
            Changed();
        }),
        layoutTab == 0 ? MapGridPanel() : FacilityPanel());

    private GridInput InitialGrid()
    {
        var scope = catalog.Scope ?? catalog.Site!.RootNodeId;
        if (lastScope != scope || lastSeries is null) return new(scope, "5", "10", "4", true, "", "1", "2");
        var rows = (int)Math.Sqrt(lastSeries.Count);
        while (lastSeries.Count % rows != 0) rows--;
        return new(scope, rows.ToString(), (lastSeries.Count / rows).ToString(), "4", true,
            lastSeries.Prefix, lastSeries.First.ToString(), lastSeries.Digits.ToString());
    }

    private Element MapGridPanel()
    {
        if (!MapEditable) return Badge("格子は下書きで配置できます。", true);
        var grid = mapGrid ??= InitialGrid();
        void EditGrid(Func<GridInput, GridInput> edit)
        {
            if (mapGrid is null || Busy || !MapEditable) return;
            mapGrid = edit(mapGrid);
            DetailChanged();
        }
        return VStack(12,
            HStack(8,
                Field("MapGridRows", "行数", grid.Rows, v => EditGrid(g => g with { Rows = v })).Width(132),
                Field("MapGridColumns", "列数", grid.Columns, v => EditGrid(g => g with { Columns = v })).Width(132)),
            Field("MapGridGap", "図形間と外周の間隔", grid.Gap, v => EditGrid(g => g with { Gap = v })),
            Check("MapGridLink", "区画番号を左上から行ごとに紐付ける", grid.Link, v => EditGrid(g => g with { Link = v })),
            grid.Link ? VStack(8,
                Choice("MapGridScope", "番号を管理する階層", catalog.Tree.Nodes.Select(n => n.Id).ToArray(), grid.Scope,
                    catalog.Tree.Path, id => EditGrid(g => g with { Scope = id })),
                Field("MapGridPrefix", "接頭辞", grid.Prefix, v => EditGrid(g => g with { Prefix = v })),
                HStack(8,
                    Field("MapGridFirst", "開始番号", grid.First, v => EditGrid(g => g with { First = v })).Width(132),
                    Field("MapGridDigits", "最小桁数", grid.Digits, v => EditGrid(g => g with { Digits = v })).Width(132))) : null,
            Btn("MapGridPlace", "格子を一括配置", () => Run(PlaceGridAsync), mapHistory.Current.Count < 1000, true));
    }

    private async Task PlaceGridAsync(CancellationToken token)
    {
        if (!MapEditable || mapGrid is not { } input || mapSource is not { } source || SiteId is not { } site) throw MapChanged();
        var current = CurrentMap;
        var rows = BurialForm.Series.Number(input.Rows);
        var columns = BurialForm.Series.Number(input.Columns);
        if (rows < 1 || columns < 1 || (long)rows * columns > 1000 - current.Shapes.Count ||
            !double.TryParse(input.Gap.Normalize(NormalizationForm.FormKC), NumberStyles.Float, CultureInfo.InvariantCulture, out var gap)
            || !double.IsFinite(gap) || gap < 0)
            throw new UseCaseException("MAP_GRID_INVALID", "行数と列数は1以上、間隔は0以上で指定してください。図形の上限は合計1,000件です。");
        Guid[]? ids = null;
        var codes = new Dictionary<Guid, string>(source.Codes);
        if (input.Link)
        {
            var series = new BurialSeries(input.Prefix, BurialForm.Series.Number(input.First), BurialForm.Series.Number(input.Digits), rows * columns);
            var list = await Send(Permission.Read, (bus, ct) => bus.SendAsync(new GetBurialSpaceList(site, input.Scope), ct), token);
            EnsureActive(token);
            if (!MapEditable || source != mapSource || SiteId != site || CurrentMap != current || mapGrid != input) throw MapChanged();
            ids = series.Resolve(list, site, input.Scope);
            var linked = current.Shapes.Select(s => s.BurialSpaceId).OfType<Guid>().ToHashSet();
            if (ids.Any(linked.Contains)) throw new UseCaseException("MAP_SPACE_LINKED", "すでに図形と紐付いている区画があります。番号範囲を確認してください。");
            foreach (var row in list) codes[row.Id] = row.Input.CodeRaw;
        }
        try { mapHistory.AddGrid(rows, columns, gap, ids); }
        catch (DomainValidationException) { throw new UseCaseException("MAP_GRID_SIZE", "格子が図面に収まりません。行数・列数・間隔を小さくしてください。"); }
        mapSource = source with { Codes = codes };
        SelectMapShapes(mapHistory.Current.Skip(current.Shapes.Count).Select(s => s.ShapeId));
        mapTab = 0;
        FitMap();
        Status = $"{rows * columns}件の図形を配置しました。配置を確認して下書きを保存してください。";
        Changed();
    }

    private Element FacilityPanel()
    {
        var markers = mapHistory.Markers;
        var selected = markers.FirstOrDefault(marker => marker.Id == mapMarkerId) ?? markers.FirstOrDefault();
        return VStack(12,
            MapEditable ? Choice("MapFacilityKind", "追加する施設", Enum.GetValues<FacilityKind>(), markerKind, FacilityMarker.Label,
                kind => { markerKind = kind; DetailChanged(); }) : null,
            MapEditable ? Btn("MapFacilityPlace", "図面をクリックして配置", () => StartMapTool(MapTool.Facility), markers.Count < 1000) : null,
            selected is null ? Label("施設は未配置です。") : VStack(12,
                Choice("MapFacilitySelection", $"配置済みの施設（{markers.Count}件）", markers, selected,
                    item => $"{FacilityMarker.Label(item.Kind)}　({item.Position.X:0.##}, {item.Position.Y:0.##})",
                    item => { mapMarkerId = item.Id; Changed(); }),
                HStack(8,
                    MapNumber("MapFacilityX", "横位置", selected.Position.X, x => MoveFacility(selected.Id, p => p with { X = x })),
                    MapNumber("MapFacilityY", "縦位置", selected.Position.Y, y => MoveFacility(selected.Id, p => p with { Y = y }))),
                MapEditable ? Btn("MapFacilityDelete", "この施設を削除", () =>
                {
                    if (!MapEditable) return;
                    mapHistory.ApplyMarkers(mapHistory.Markers.Where(item => item.Id != selected.Id));
                    mapMarkerId = null;
                    Changed();
                }) : null));
    }

    private void MoveFacility(Guid id, Func<MapPoint, MapPoint> edit)
    {
        if (!MapEditable) return;
        try
        {
            mapHistory.ApplyMarkers(mapHistory.Markers.Select(item => item.Id == id ? item with { Position = edit(item.Position) } : item));
            Error = "";
        }
        catch (DomainValidationException) { Error = "施設は図面内に配置してください。"; }
    }

    private void PlaceFacility(MapPoint position)
    {
        if (!MapEditable || mapHistory.Markers.Count >= 1000) return;
        var added = new MapMarkerDraft(Guid.NewGuid(), markerKind, position);
        mapHistory.ApplyMarkers(mapHistory.Markers.Append(added));
        mapMarkerId = added.Id;
        mapTool = MapTool.Select;
        mapInspector = true;
        mapTab = 4;
        layoutTab = 1;
        Error = "";
    }
}
