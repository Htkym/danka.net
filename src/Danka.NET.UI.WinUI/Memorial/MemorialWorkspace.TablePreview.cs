using Danka.NET.Application.Tables;
using Danka.NET.Domain.Tables;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Native = Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private TablePdfPreview? tablePreview;
    private CancellationTokenSource? rendering;
    private (BitmapImage Image, uint Page, uint Count)? tableSheet;
    private Native.ScrollViewer? viewport;
    private string previewError = "";
    private bool waitingForComposition;
    private bool CanOutputTable => tablePreview is not null && tableSheet is not null && rendering is null &&
        readingTable is null && !AutoSaving && (!AutoSaveActive || !TableDirty);

    protected override void OnUnmount()
    {
        StopTableWork();
        EditingComposition.Changed -= OnTableComposition;
    }

    protected override void OnVisibilityChanged(bool shown)
    {
        if (tableDraft is null) return;
        if (shown) RefreshTable(reset: false);
        else StopTableWork();
    }

    private void OnTableComposition()
    {
        if (!waitingForComposition || tableDraft is null || !Active || EditingComposition.IsComposing) return;
        RefreshPreview();
        Changed();
    }

    private void StopTableWork(bool keepPage = false)
    {
        readingTable?.Cancel();
        readingTable = null;
        ClearPreview(keepPage);
    }

    private void ClearPreview(bool keepPage)
    {
        rendering?.Cancel();
        rendering = null;
        tablePreview?.Dispose();
        tablePreview = null;
        previewError = "";
        waitingForComposition = false;
        if (!keepPage) tableSheet = null;
    }

    private void RefreshPreview()
    {
        var available = tableRoster is { } candidates && tableDraft is not null && Active && YearValid &&
            (SelectedCount > 0 || Definition.Layout is { SkipEmptyGroups: false, ShowGroupHeader: true } && candidates.HasHeadings);
        ClearPreview(available);
        if (!available || readingTable is not null) return;
        if (EditingComposition.IsComposing)
        {
            waitingForComposition = true;
            return;
        }
        var request = new GetTableRows(Definition with { Selection = tableSelection }, tableYear, [.. omitted]);
        _ = RenderTableAsync(tableSheet?.Page ?? 0, new PreviewTablePdf(request, tableRoster!.ContentSequence));
    }

    private async Task RenderTableAsync(uint page, PreviewTablePdf? request = null)
    {
        if (rendering is not null || Busy && request is null) return;
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(SessionToken);
        rendering = pending;
        var token = pending.Token;
        var source = tablePreview;
        tablePreview = null;
        Changed();
        try
        {
            if (request is not null)
            {
                await Task.Delay(140, token);
                source = await Send(Permission.ExportLedgerPdf, (bus, ct) => bus.SendAsync(request, ct), token);
                EnsureActive(token);
            }
            if (source is null || rendering != pending || !Active) return;
            var result = await WorkspaceFileInteraction.TablePageAsync(source, page, token);
            EnsureActive(token);
            if (rendering != pending || !Active) return;
            tableSheet = result;
            tablePreview = source;
            source = null;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (rendering != pending || token.IsCancellationRequested) return;
            previewError = ErrorMessage(error);
            tableSheet = null;
        }
        finally
        {
            source?.Dispose();
            if (rendering == pending)
            {
                rendering = null;
                Changed();
            }
        }
    }

    private Element TablePreviewPane()
    {
        var current = tableSheet?.Page ?? 0;
        var pages = tableSheet?.Count ?? 0;
        var busy = readingTable is not null || rendering is not null || waitingForComposition;
        var ready = tableSheet.HasValue && !busy;
        var pageLabel = pages == 0 ? "― / ―" : $"{current + 1} / {pages}";
        var count = tablePreview?.RowCount ?? tableRoster?.Count(Manual ? ManualIds : null, omitted) ?? 0;
        var page = Definition.Page;
        var paper = $"{page.PaperSize}・{(page.Orientation == TableOrientation.Portrait ? "縦" : "横")}";
        void Zoom(float factor)
        {
            if (viewport is { } view) view.ChangeView(null, null, Math.Clamp(view.ZoomFactor * factor, 1, 6), true);
        }
        var header = Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
            HStack(10, Label("印刷プレビュー", 16, true).VAlign(VerticalAlignment.Center),
                Label(busy ? "更新中…" : $"{paper}　{count:N0}件", 13).AutomationId("TableOutputCount")
                    .VAlign(VerticalAlignment.Center).Foreground(Theme.SecondaryText)),
            Btn("TableExpand", fullPreview ? "編集に戻る" : "大きく表示", () =>
            {
                fullPreview = !fullPreview;
                Changed();
            }).Grid(column: 1));
        var controls = Toolbar(
            Btn("TablePreviewPrevious", "‹", () => _ = RenderTableAsync(current - 1), ready && current > 0)
                .AutomationName("前のページ").ToolTip("前のページ"),
            Label(pageLabel).AutomationId("TablePreviewPage").AutomationName(pageLabel + " ページ").Margin(2, 6),
            Btn("TablePreviewNext", "›", () => _ = RenderTableAsync(current + 1), ready && current + 1 < pages)
                .AutomationName("次のページ").ToolTip("次のページ"),
            Btn("TablePreviewZoomOut", "−", () => Zoom(1 / 1.4f), ready).AutomationName("縮小").ToolTip("縮小"),
            Btn("TablePreviewZoomIn", "＋", () => Zoom(1.4f), ready).AutomationName("拡大").ToolTip("拡大"),
            Btn("TablePreviewFit", "全体表示", () => viewport?.ChangeView(0, 0, 1, true), ready));
        var warnings = tablePreview?.Warnings;
        var paperView = tableSheet.HasValue ? PreviewImage(tableSheet.Value.Image, pageLabel).Opacity(busy ? 0.65 : 1) :
            previewError.Length != 0 ? Empty(previewError, Btn("TablePreviewRetry", "再試行", () => { RefreshTable(false); Changed(); })) :
            !YearValid ? Empty("対象年を確認してください。") :
            tableReadError.Length != 0 ? Empty(tableReadError) :
            busy ? null :
            Empty(Manual ? "一覧でチェックを付けると、ここに表が表示されます。" : "出力する記録がありません。",
                fullPreview || tableStep != 0 ? Btn("TableShowPeople", "一覧から選ぶ", () =>
                {
                    fullPreview = false;
                    tableStep = 0;
                    Changed();
                }) : null);
        return Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star(), GridSize.Auto, GridSize.Auto],
            header.Margin(bottom: 10),
            Border(Grid([GridSize.Star()], [GridSize.Star()], paperView,
                    busy ? ProgressIndeterminate().VAlign(VerticalAlignment.Top) : null))
                .Background(Theme.SolidBackground).CornerRadius(6).Padding(10).Grid(row: 1),
            warnings is { Count: > 0 } ? FormScroll(Label(string.Join("\n", warnings), 12))
                .MaxHeight(64).Margin(top: 8).Grid(row: 2) : null,
            controls.HAlign(HorizontalAlignment.Center).Margin(top: 10).Grid(row: 3));
    }

    private Element PreviewImage(BitmapImage bitmap, string pageLabel) =>
        XamlHost(CreateViewport, element =>
        {
            var view = (Native.ScrollViewer)element;
            viewport = view;
            var image = (Native.Image)view.Content;
            if (image.Source == bitmap) return;
            image.Source = bitmap;
            AutomationProperties.SetName(image, "印刷プレビュー　" + pageLabel + " ページ");
            FitImage(view);
        }, "TablePaper").AutomationId("TablePreviewScroll").OnUnmount(element =>
        {
            if (viewport == element) viewport = null;
            var view = (Native.ScrollViewer)element;
            ((Native.Image)view.Content).Source = null;
        });

    private static Native.ScrollViewer CreateViewport()
    {
        var image = new Native.Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(image, "TablePreviewImage");
        var view = new Native.ScrollViewer
        {
            Content = image,
            HorizontalScrollMode = Native.ScrollMode.Enabled, VerticalScrollMode = Native.ScrollMode.Enabled,
            HorizontalScrollBarVisibility = Native.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Native.ScrollBarVisibility.Auto,
            ZoomMode = Native.ZoomMode.Enabled, MinZoomFactor = 1, MaxZoomFactor = 6,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        view.SizeChanged += static (sender, _) => FitImage((Native.ScrollViewer)sender);
        return view;
    }

    private static void FitImage(Native.ScrollViewer view)
    {
        if (view.Content is not Native.Image { Source: BitmapImage bitmap } image ||
            view.ActualWidth <= 0 || view.ActualHeight <= 0 || bitmap.PixelWidth <= 0 || bitmap.PixelHeight <= 0) return;
        var scale = Math.Min(view.ActualWidth / bitmap.PixelWidth, view.ActualHeight / bitmap.PixelHeight);
        image.Width = bitmap.PixelWidth * scale;
        image.Height = bitmap.PixelHeight * scale;
    }
}
