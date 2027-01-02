using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Common;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Maps;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private sealed record MapGuide(MapPoint? Entrance = null, MapPoint? Start = null, MapPoint? End = null,
        bool Background = false, bool ZoomToSelection = false);

    private int mapLayer;
    private MapGuide mapGuide = new();
    private CanvasAnimatedControl? mapCanvas;
    private readonly Dictionary<Guid, CanvasBitmap> mapBitmaps = [];
    private CancellationTokenSource? mapDecode;
    private Guid? requestedAsset;
    private MapBackgroundInput? MapLayer => mapLayer switch
    {
        1 => mapContent.InternalBackground,
        2 => mapContent.VisitorBackground,
        _ => null
    };

    private void MountMap(CanvasAnimatedControl canvas)
    {
        if (mapCanvas == canvas) return;
        UnmountMap();
        mapCanvas = canvas;
        canvas.Paused = true;
        canvas.ActualThemeChanged += MapThemeChanged;
        canvas.PointerExited += MapPointerExited;
        canvas.RightTapped += MapRightTapped;
        canvas.DoubleTapped += MapDoubleTapped;
    }

    private void MapThemeChanged(FrameworkElement sender, object args) => InvalidateMap();

    private void ReleaseMapBitmap()
    {
        mapDecode?.Cancel();
        mapDecode = null;
        lock (mapDrawGate)
        {
            mapFrame = null;
            foreach (var bitmap in mapBitmaps.Values) bitmap.Dispose();
            mapBitmaps.Clear();
            requestedAsset = null;
            mapBrushes?.Dispose();
            mapBrushes = null;
        }
    }

    private void UnmountMap()
    {
        if (mapCanvas is { } canvas)
        {
            canvas.ActualThemeChanged -= MapThemeChanged;
            canvas.PointerExited -= MapPointerExited;
            canvas.RightTapped -= MapRightTapped;
            canvas.DoubleTapped -= MapDoubleTapped;
            Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(canvas, null);
        }
        mapFlyout?.Hide();
        mapFlyout = null;
        ResetMapCursor();
        mapCanvas = null;
        mapDrag = null;
        mapList = null;
        mapIndex = null;
        ReleaseMapBitmap();
    }

    private Task CreateMapResourcesAsync(CanvasAnimatedControl canvas)
    {
        if (canvas != mapCanvas) return Task.CompletedTask;
        ReleaseMapBitmap();
        mapBrushes = new();
        InvalidateMap();
        return LoadMapLayerAsync(canvas);
    }

    private async Task LoadMapLayerAsync(CanvasAnimatedControl canvas)
    {
        if (canvas != mapCanvas || mapBrushes is null || requestedAsset == MapLayer?.AssetId) return;
        mapDecode?.Cancel();
        mapDecode = null;
        requestedAsset = MapLayer?.AssetId;
        if (requestedAsset is not { } id || mapBitmaps.ContainsKey(id)) return;
        using var decoder = mapDecode = new();
        var ct = decoder.Token;
        CanvasBitmap? bitmap = null;
        try
        {
            using var image = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetMapImage(id), token), ct);
            if (!MemoryMarshal.TryGetArray(image.PngBytes, out var bytes) || bytes.Array is null)
                throw new InvalidDataException();
            try
            {
                using var memory = new MemoryStream(bytes.Array, bytes.Offset, bytes.Count, writable: false);
                using var stream = memory.AsRandomAccessStream();
                bitmap = await CanvasBitmap.LoadAsync(canvas, stream, 96f).AsTask(ct);
            }
            finally { CryptographicOperations.ZeroMemory(bytes.AsSpan()); }
            EnsureActive(ct);
            if (decoder != mapDecode || canvas != mapCanvas || MapLayer?.AssetId != id) return;
            mapBitmaps[id] = bitmap;
            bitmap = null;
            InvalidateMap();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || Runtime.Session.Current is null) { }
        catch (Exception error)
        {
            if (decoder != mapDecode || canvas != mapCanvas || Runtime.Session.Current is null) return;
            if (canvas.Device.IsDeviceLost(error.HResult))
            {
                canvas.Device.RaiseDeviceLost();
                return;
            }
            Error = "背景画像を表示できません。素材を確認して、背景を選び直してください。";
            Changed();
        }
        finally
        {
            if (mapDecode == decoder) mapDecode = null;
            bitmap?.Dispose();
        }
    }

    private Element MapBackgroundPanel()
    {
        var visitor = mapLayer == 2;
        var layer = MapLayer;
        void EditPlacement(Func<MapBackgroundInput, MapBackgroundInput?> update)
        {
            if (MapLayer is not { } current || (mapLayer == 2) != visitor || current.AssetId != layer?.AssetId) return;
            var next = update(current);
            if (next != current) PlaceMapImage(visitor, next);
        }

        var approved = mapSource?.Version.ActiveApprovalRevision is not null && mapContent.VisitorBackgroundApprovalId.HasValue;
        return VStack(12,
            Switcher("MapLayers", ["背景なし", "内部用", "来訪者用"], mapLayer, value => { mapLayer = value; Changed(); }),
            MapEditable ? Toolbar(
                Btn("MapImportInternal", "内部用を取り込む", () => Run(ct => ImportMapImageAsync(false, ct))),
                Btn("MapImportVisitor", "来訪者用を取り込む", () => Run(ct => ImportMapImageAsync(true, ct)))) : null,
            MapEditable ? Label("PNG / JPEG / PDF、64 MiB 以下。来訪者用に個人情報を含めないでください。", 12) : null,
            layer is { } image ? VStack(8,
                Label(visitor ? "来訪者用の配置" : "内部用の配置", 16, true),
                MapNumbers(MapNumber("MapScale", "倍率", image.Scale, scale => EditPlacement(current => current with { Scale = scale })),
                HStack(8,
                    MapNumber("MapOffsetX", "横位置", image.OffsetX, x => EditPlacement(current => current with { OffsetX = x })),
                    MapNumber("MapOffsetY", "縦位置", image.OffsetY, y => EditPlacement(current => current with { OffsetY = y })))),
                MapEditable ? Btn("MapRemoveImage", "この背景を外す", () => EditPlacement(_ => null)) : null)
                : null,
            mapContent.VisitorBackground is not null ? Badge(approved ? "来訪者用背景を承認済み" : "来訪者用背景は未承認", !approved) : null,
            Allowed(Permission.ApproveVisitorBackground) && mapContent.VisitorBackground is not null && !MapDirty
                ? approved ? Btn("MapRevoke", "背景の承認を取り消す…", () => RequestMapAction(MapAction.Revoke))
                    : MapEditable ? Btn("MapApprove", "来訪者用背景を承認…", () => RequestMapAction(MapAction.Approve)) : null
                : null);
    }

    private void PlaceMapImage(bool visitor, MapBackgroundInput? value)
    {
        if (!MapEditable) return;
        if (value is { Scale: <= 0 })
        {
            Error = "倍率には正の値を入力してください。";
            return;
        }
        if (visitor)
        {
            mapContent = mapContent with { VisitorBackground = value, VisitorBackgroundApprovalId = null };
            mapGuide = mapGuide with { Background = false };
        }
        else mapContent = mapContent with { InternalBackground = value };
        mapLayer = value is null ? 0 : visitor ? 2 : 1;
        Error = "";
        MapEdited();
    }

    private async Task ImportMapImageAsync(bool visitor, CancellationToken ct)
    {
        if (!MapEditable || !await FlushMapBeforeCommandAsync(ct) || mapSource is not { } source) return;
        var before = mapContent;
        using var picked = await Runtime.Files.ChooseImageAsync(ct);
        EnsureActive(ct);
        if (picked is null) return;
        if (mapSource != source || before != mapContent || !MapEditable) throw MapChanged();
        var kind = visitor ? AssetKind.VisitorMapImage : AssetKind.InternalMapImage;
        var digest = Convert.ToHexString(SHA256.HashData(picked.Bytes.Span));
        var operation = Operation((source.Version.Id, source.Version.Revision, kind, picked.Name, digest));
        var request = new ImportMapImage(operation, picked.Name, kind, picked.Bytes);
        var result = await Send(Permission.EditDraftMap, (bus, token) => bus.SendAsync(request, token), ct);
        if (mapSource != source || before != mapContent || !MapEditable) throw MapChanged();
        var scale = Math.Min(before.CanvasWidth / result.Width, before.CanvasHeight / result.Height);
        PlaceMapImage(visitor, new(result.ImageAssetId, scale, (before.CanvasWidth - result.Width * scale) / 2,
            (before.CanvasHeight - result.Height * scale) / 2));
        Status = "背景を取り込みました。";
    }

    private async Task ConfirmMapImageAsync(MapSnapshot source, CancellationToken ct)
    {
        var background = source.Version.Content.VisitorBackground ?? throw MapChanged();
        using var image = await Send(Permission.ApproveVisitorBackground,
            (bus, token) => bus.SendAsync(new GetMapImage(background.AssetId), token), ct);
        if (image.AssetId != background.AssetId || source != mapSource || mapContent.VisitorBackground != background) throw MapChanged();
        if (!await Runtime.Files.ConfirmVisitorBackgroundAsync(image.PngBytes, ct))
            throw new UseCaseException("MAP_CANCELLED", "背景の承認を中止しました。");
        EnsureActive(ct);
        if (source != mapSource || mapContent != source.Version.Content || mapAction != MapAction.Approve) throw MapChanged();
    }

    private bool MapPublished => mapSource is { Version.Status: MapRevisionStatus.Published } source &&
        source.Document.PublishedRevisionId == source.Version.Id;

    private Element MapGuidePanel()
    {
        if (!MapPublished) return Badge("現在の公開版で来訪者案内PDFを作成できます。", true);
        if (!Allowed(Permission.ExportVisitorGuide)) return Badge("案内PDFの出力権限がありません。", true);
        var ready = MapShape is { } shape && MapConfirmed(shape);
        var canInclude = mapSource?.Version.ActiveApprovalRevision is not null && mapContent.VisitorBackgroundApprovalId.HasValue;
        return VStack(12,
            Badge(ready ? $"案内先　{MapCode(MapShape?.BurialSpaceId)}" : "確認済みの区画図形を選択してください。", !ready),
            Switcher("MapGuideArea", ["全体図", "エリア拡大図"], mapGuide.ZoomToSelection ? 1 : 0, value =>
            {
                mapGuide = mapGuide with { ZoomToSelection = value == 1 };
                Changed();
            }),
            Check("MapGuideBackground", "承認済みの来訪者用背景を含める", mapGuide.Background, include =>
            {
                mapGuide = mapGuide with { Background = include };
                mapLayer = include ? 2 : 0;
                Changed();
            }, canInclude),
            Toolbar(
                Btn("MapPlaceEntrance", "クリックして入口を置く", () => StartMapTool(MapTool.Entrance)),
                Btn("MapPlaceArrow", "ドラッグして矢印を引く", () => StartMapTool(MapTool.Arrow))),
            Check("MapGuideEntrance", mapHistory.Markers.Any(m => m.Kind == FacilityKind.Entrance) ? "今回だけ入口を変更" : "入口を表示", mapGuide.Entrance.HasValue, show =>
            {
                mapGuide = mapGuide with { Entrance = show ? new(mapContent.CanvasWidth / 2, mapContent.CanvasHeight * 0.8) : null };
                Changed();
            }),
            Check("MapGuideArrow", "矢印を表示", mapGuide.Start.HasValue, show =>
            {
                mapGuide = mapGuide with
                {
                    Start = show ? new(mapContent.CanvasWidth / 4, mapContent.CanvasHeight / 2) : null,
                    End = show ? new(mapContent.CanvasWidth / 2, mapContent.CanvasHeight / 2) : null
                };
                Changed();
            }),
            mapGuide.Entrance.HasValue || mapGuide.Start.HasValue ? MapNumbers(
                MapGuideFields("Entrance", "入口", () => mapGuide.Entrance, value => mapGuide = mapGuide with { Entrance = value }),
                MapGuideFields("Start", "始点", () => mapGuide.Start, value => mapGuide = mapGuide with { Start = value }),
                MapGuideFields("End", "終点", () => mapGuide.End, value => mapGuide = mapGuide with { End = value })) : null,
            Btn("MapPreviewGuide", "案内PDFを確認して保存…", () => Run(ExportMapGuideAsync),
                ready && !MapDirty && (mapGuide.Start is null || mapGuide.Start != mapGuide.End), true));
    }

    private Element? MapGuideFields(string id, string label, Func<MapPoint?> read, Action<MapPoint> change)
    {
        if (read() is not { } point) return null;
        void Update(Func<MapPoint, MapPoint> edit)
        {
            if (read() is not { } current) return;
            var next = edit(current);
            if (next.X < 0 || next.X > mapContent.CanvasWidth || next.Y < 0 || next.Y > mapContent.CanvasHeight)
            {
                Error = "入口と矢印は図面内に配置してください。";
                return;
            }
            change(next);
            Error = "";
        }
        return HStack(8,
            MapNumber($"Map{id}X", $"{label} X", point.X, x => Update(current => current with { X = x }), true),
            MapNumber($"Map{id}Y", $"{label} Y", point.Y, y => Update(current => current with { Y = y }), true));
    }

    private void StartMapTool(MapTool tool)
    {
        CancelMapTool();
        mapTool = tool;
        mapInspector = false;
        mapCanvas?.Focus(FocusState.Programmatic);
        Changed();
    }

    private async Task ExportMapGuideAsync(CancellationToken ct)
    {
        if (mapSource is not { } source || MapShape is not { } shape || !MapPublished || !MapConfirmed(shape) || MapDirty)
            throw MapChanged();
        var guide = mapGuide;
        void CheckSelection()
        {
            EnsureActive(ct);
            if (!MapPublished || source != mapSource || shape != MapShape || guide != mapGuide || MapDirty) throw MapChanged();
        }
        var request = new PreviewVisitorGuide(source.Version.Id, shape.ShapeId, guide.Background, guide.Entrance, guide.Start, guide.End, guide.ZoomToSelection);
        using (var preview = await Send(Permission.ExportVisitorGuide, (bus, token) => bus.SendAsync(request, token), ct))
        {
            CheckSelection();
            if (!await Runtime.Files.ConfirmGuideAsync(preview.PdfBytes, ct)) return;
        }
        CheckSelection();
        var path = await Runtime.Files.ChooseOutputPathAsync("visitor-guide.pdf", ".pdf", ct);
        CheckSelection();
        if (string.IsNullOrWhiteSpace(path)) return;
        var export = new ExportVisitorGuide(source.Version.Id, shape.ShapeId, path, guide.Background,
            guide.Entrance, guide.Start, guide.End, GuideConfirmed: true, ZoomToSelection: guide.ZoomToSelection);
        var result = await Send(Permission.ExportVisitorGuide, (bus, token) => bus.SendAsync(export, token), ct);
        Status = $"案内PDFを保存しました（{result.BytesWritten:N0} バイト）。";
        await Runtime.Files.OfferOutputActionsAsync(path, ct);
    }
}
