using Danka.NET.Application.Tables;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Danka.NET.UI.WinUI;

internal enum TableOutput { Preview, Save, Print, Cancel }

public sealed partial class WorkspaceFileInteraction
{
    internal async Task<TableOutput> PreviewTablePdfAsync(TablePdfPreview preview, CancellationToken ct)
    {
        using var input = new InMemoryRandomAccessStream();
        using var writer = input.AsStreamForWrite();
        await writer.WriteAsync(preview.PdfBytes, ct);
        await writer.FlushAsync(ct);
        input.Seek(0);
        var document = await PdfDocument.LoadFromStreamAsync(input).AsTask(ct);
        var dialog = interaction.Dialog("印刷プレビュー", "");
        dialog.Resources["ContentDialogMaxWidth"] = 1120d;
        dialog.PrimaryButtonText = "このまま印刷";
        dialog.SecondaryButtonText = "PDFとして保存…";
        dialog.CloseButtonText = "閉じる";
        var image = new Image { Stretch = Stretch.Uniform };
        AutomationProperties.SetAutomationId(image, "TablePreviewImage");
        var viewport = new ScrollViewer
        {
            Content = image, Width = Math.Clamp(dialog.XamlRoot.Size.Width - 144, 240, 1020),
            Height = Math.Clamp(dialog.XamlRoot.Size.Height - (preview.Warnings.Count > 0 ? 384 : 304), 120, 720),
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ZoomMode = ZoomMode.Enabled, MinZoomFactor = 1, MaxZoomFactor = 6
        };
        AutomationProperties.SetAutomationId(viewport, "TablePreviewScroll");
        var page = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(page, "TablePreviewPage");
        Button ButtonFor(string id, string text, Action? click = null)
        {
            var button = new Button { Content = text };
            AutomationProperties.SetAutomationId(button, "TablePreview" + id);
            if (click is not null) button.Click += (_, _) => click();
            return button;
        }

        uint currentPage = 0;
        Task? rendering = null;
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var previous = ButtonFor("Previous", "◀ 前のページ");
        var next = ButtonFor("Next", "次のページ ▶");
        previous.Click += (_, _) => rendering = DisplayAsync(currentPage - 1);
        next.Click += (_, _) => rendering = DisplayAsync(currentPage + 1);
        void Fit() => viewport.ChangeView(0, 0, 1, true);
        void Zoom(float factor) => viewport.ChangeView(null, null, Math.Clamp(viewport.ZoomFactor * factor, 1, 6), true);
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Children =
            {
                previous, page, next, ButtonFor("ZoomIn", "拡大", () => Zoom(1.5f)),
                ButtonFor("ZoomOut", "縮小", () => Zoom(1 / 1.5f)), ButtonFor("Fit", "全体表示", Fit)
            }
        };
        var content = new StackPanel { Spacing = 8, Children = { controls, viewport } };
        if (preview.Warnings.Count != 0)
            content.Children.Add(new ScrollViewer { MaxHeight = 80, Content = new TextBlock
            {
                Text = string.Join("\n", preview.Warnings), TextWrapping = TextWrapping.Wrap
            }});
        dialog.Content = content;
        await DisplayAsync(0);
        try
        {
            return await WorkspaceInteraction.ShowAsync(dialog, result => result switch
            {
                ContentDialogResult.Primary => TableOutput.Print,
                ContentDialogResult.Secondary => TableOutput.Save,
                _ => TableOutput.Cancel
            }, ct);
        }
        finally
        {
            pending.Cancel();
            if (rendering is not null) await rendering;
        }

        async Task DisplayAsync(uint index)
        {
            previous.IsEnabled = next.IsEnabled = dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = false;
            try
            {
                var bitmap = await RenderPageAsync(document, index, 2000, pending.Token);
                if (pending.IsCancellationRequested) return;
                var scale = Math.Min(viewport.Width / bitmap.PixelWidth, viewport.Height / bitmap.PixelHeight);
                image.Width = bitmap.PixelWidth * scale;
                image.Height = bitmap.PixelHeight * scale;
                image.Source = bitmap;
                currentPage = index;
                page.Text = $"{index + 1} / {document.PageCount} ページ";
                AutomationProperties.SetName(image, "印刷プレビュー　" + page.Text);
                Fit();
                dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = true;
            }
            catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                image.Source = null;
                page.Text = "ページを表示できませんでした。";
            }
            finally
            {
                previous.IsEnabled = currentPage > 0;
                next.IsEnabled = currentPage + 1 < document.PageCount;
            }
        }
    }
}
