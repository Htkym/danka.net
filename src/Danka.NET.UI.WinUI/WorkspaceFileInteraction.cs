using System.Security.Cryptography;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Common;
using Microsoft.Windows.Storage.Pickers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Danka.NET.UI.WinUI;

public sealed class WorkspaceFileInteraction(Func<IntPtr> getWindowHandle, WorkspaceInteraction interaction)
{
    public async ValueTask<bool> ConfirmVisitorBackgroundAsync(ReadOnlyMemory<byte> png, CancellationToken cancellationToken)
    {
        using var input = new InMemoryRandomAccessStream();
        using var writer = input.AsStreamForWrite();
        await writer.WriteAsync(png, cancellationToken); await writer.FlushAsync(cancellationToken); input.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(input).AsTask(cancellationToken);
        var image = new Image { Source = bitmap, Width = bitmap.PixelWidth, Height = bitmap.PixelHeight, Stretch = Stretch.Fill };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(image, "承認対象の来訪者用背景の全画像");
        var scroll = new ScrollViewer
        {
            Content = image, Width = 680, Height = 440, ZoomMode = ZoomMode.Enabled, MinZoomFactor = 0.01f, MaxZoomFactor = 8,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Enabled
        };
        var whole = new Button { Content = "画像全体" };
        var actual = new Button { Content = "原寸で確認" };
        void Fit() => scroll.ChangeView(0, 0, (float)Math.Clamp(Math.Min(680d / bitmap.PixelWidth, 440d / bitmap.PixelHeight), 0.01, 8));
        whole.Click += (_, _) => Fit(); actual.Click += (_, _) => scroll.ChangeView(null, null, 1);
        scroll.Loaded += (_, _) => Fit();
        var dialog = interaction.Dialog("来訪者用背景の全画像を確認", string.Empty);
        dialog.IsPrimaryButtonEnabled = false;
        actual.Click += (_, _) => dialog.IsPrimaryButtonEnabled = true;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(whole, "FitVisitorImage");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(actual, "ActualSizeVisitorImage");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(scroll, "VisitorImageScroll");
        dialog.Resources["ContentDialogMaxWidth"] = 760d;
        dialog.Content = new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = "原寸表示や拡大・スクロールで隅々まで確認してください。氏名などの個人情報が含まれず、来訪者への提供に適した画像であることを確認します。", TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap },
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { whole, actual } }, scroll
        }};
        dialog.PrimaryButtonText = "全画像を確認して承認"; dialog.CloseButtonText = "キャンセル";
        return await WorkspaceInteraction.ShowAsync(dialog, result => result == ContentDialogResult.Primary, cancellationToken);
    }

    public async ValueTask<bool> ConfirmGuideAsync(ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken)
    {
        using var input = new InMemoryRandomAccessStream();
        using var writer = input.AsStreamForWrite();
        await writer.WriteAsync(pdf, cancellationToken); await writer.FlushAsync(cancellationToken); input.Seek(0);
        var document = await PdfDocument.LoadFromStreamAsync(input).AsTask(cancellationToken);
        if (document.PageCount != 1) throw new UseCaseException("GUIDE_PREVIEW_INVALID", "案内PDFを確認できません。");
        using var page = document.GetPage(0);
        using var imageStream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(imageStream, new PdfPageRenderOptions { DestinationWidth = 1200 }).AsTask(cancellationToken);
        imageStream.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(imageStream).AsTask(cancellationToken);
        var dialog = interaction.Dialog("案内PDFを確認してください", string.Empty);
        dialog.Resources["ContentDialogMaxWidth"] = 1040d;
        dialog.Content = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "目的の墓所、入口と矢印、紙面の見やすさを確認してください。", TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap },
                new Image { Source = bitmap, Stretch = Stretch.Uniform, MaxWidth = 960, MaxHeight = 560 }
            }
        };
        dialog.PrimaryButtonText = "確認して保存先を選択";
        dialog.CloseButtonText = "キャンセル";
        return await WorkspaceInteraction.ShowAsync(dialog, result => result == ContentDialogResult.Primary, cancellationToken);
    }

    public async ValueTask<PickedImage?> ChooseImageAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var picker = new FileOpenPicker(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(getWindowHandle()));
        picker.FileTypeFilter.Add(".png"); picker.FileTypeFilter.Add(".jpg"); picker.FileTypeFilter.Add(".jpeg");
        var selected = await picker.PickSingleFileAsync().AsTask(cancellationToken);
        if (selected is null) return null;
        await using var stream = new FileStream(selected.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length is 0 or > MapImageService.MaxFileBytes) throw new UseCaseException("MAP_IMAGE_INVALID", "64MiB以下のPNGまたはJPEGを選択してください。");
        var bytes = new byte[(int)stream.Length];
        try
        {
            await stream.ReadExactlyAsync(bytes, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new(Path.GetFileName(selected.Path), bytes);
        }
        catch { CryptographicOperations.ZeroMemory(bytes); throw; }
    }

    public async ValueTask<string?> ChooseOutputPathAsync(string suggestedName, string extension, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (extension is not (".pdf" or ".csv" or ".dankabackup" or ".dankaexport")) throw new ArgumentOutOfRangeException(nameof(extension));
        var picker = new FileSavePicker(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(getWindowHandle()))
        {
            SuggestedFileName = suggestedName,
            DefaultFileExtension = extension,
            CommitButtonText = "保存先を選択"
        };
        picker.FileTypeChoices.Add(extension[1..].ToUpperInvariant(), new List<string> { extension });
        // Windows App SDK pickers return only a path. The application owns creation and never overwrites an existing output.
        var selected = await picker.PickSaveFileAsync().AsTask(cancellationToken);
        return selected?.Path;
    }
}
