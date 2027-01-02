using System.Diagnostics;
using System.Drawing.Printing;
using System.Security.Cryptography;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Common;
using Microsoft.Windows.Storage.Pickers;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Danka.NET.UI.WinUI;

public sealed partial class WorkspaceFileInteraction(Func<IntPtr> getWindowHandle, WorkspaceInteraction interaction)
{
    public async ValueTask OfferOutputActionsAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (!Path.IsPathFullyQualified(path) || extension is not (".pdf" or ".csv" or ".dankabackup" or ".dankaexport"))
            throw new ArgumentException("Unsupported output path.", nameof(path));
        var dialog = interaction.Dialog("ファイルを保存しました", path);
        var folder = new Button { Content = "フォルダーを表示" };
        AutomationProperties.SetAutomationId(folder, "ShowOutputFolder");
        var showFolder = false;
        folder.Click += (_, _) => { showFolder = true; dialog.Hide(); };
        dialog.Content = new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = path, TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap, IsTextSelectionEnabled = true }, folder
        }};
        if (extension is ".pdf" or ".csv")
        {
            dialog.PrimaryButtonText = "ファイルを開く";
            dialog.SecondaryButtonText = "このまま印刷";
        }
        dialog.CloseButtonText = "閉じる";
        dialog.DefaultButton = ContentDialogButton.Close;
        var action = await WorkspaceInteraction.ShowAsync(dialog, value => value, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!showFolder && action == ContentDialogResult.None) return;
        var printing = action == ContentDialogResult.Secondary;
        try
        {
            if (printing && extension == ".pdf")
            {
                await PrintPdfAsync(Path.GetFileName(path), (job, ct) => ReportPrinter.PrintAsync(job, path, ct), cancellationToken);
                return;
            }
            var target = showFolder ? Path.GetDirectoryName(path)! : path;
            if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0) throw new IOException();
            cancellationToken.ThrowIfCancellationRequested();
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Verb = printing ? "print" : "open" });
        }
        catch (Exception error) when (error is not (OperationCanceledException or UseCaseException or OutOfMemoryException))
        {
            throw new UseCaseException("OUTPUT_ACTION_FAILED", printing
                ? "ファイルは保存済みです。印刷を開始できませんでした。プリンターと関連付けを確認してください。"
                : "ファイルは保存済みです。保存先とファイルの関連付けを確認してください。");
        }
    }

    internal async Task PrintPdfAsync(string title, Func<PrintDocument, CancellationToken, Task> print,
        CancellationToken token, Func<Task>? validatePreview = null)
    {
        var printers = await Task.Run(() => (Names: PrinterSettings.InstalledPrinters.Cast<string>().ToArray(),
            Default: new PrinterSettings().PrinterName), token);
        token.ThrowIfCancellationRequested();
        if (printers.Names.Length == 0) throw new UseCaseException("NO_PRINTER",
            (validatePreview is null ? "PDFは保存済みです。" : "") + "印刷できるプリンターがありません。");
        var printer = new ComboBox { Header = "プリンター", ItemsSource = printers.Names, SelectedItem = printers.Default };
        AutomationProperties.SetAutomationId(printer, "OutputPrinter");
        var dialog = interaction.Dialog("PDFを全ページ印刷", string.Empty);
        dialog.Content = new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = title, TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap }, printer
        }};
        dialog.PrimaryButtonText = "印刷";
        dialog.CloseButtonText = "キャンセル";
        dialog.IsPrimaryButtonEnabled = printer.SelectedIndex >= 0;
        printer.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = printer.SelectedIndex >= 0;
        if (!await WorkspaceInteraction.ShowAsync(dialog, result => result == ContentDialogResult.Primary, token)
            || printer.SelectedItem is not string name) return;
        if (validatePreview is not null) await validatePreview();
        token.ThrowIfCancellationRequested();
        await Task.Run(async () =>
        {
            using var job = new PrintDocument { DocumentName = "Danka.NET" };
            job.PrinterSettings.PrinterName = name;
            await print(job, token);
        }, token);
    }

    public async ValueTask<bool> ConfirmVisitorBackgroundAsync(ReadOnlyMemory<byte> png, CancellationToken cancellationToken)
    {
        using var input = new InMemoryRandomAccessStream();
        using var writer = input.AsStreamForWrite();
        await writer.WriteAsync(png, cancellationToken); await writer.FlushAsync(cancellationToken); input.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(input).AsTask(cancellationToken);
        var dialog = interaction.Dialog("来訪者用背景の全画像を確認", string.Empty);
        dialog.IsPrimaryButtonEnabled = false;
        var image = new Image { Source = bitmap, Stretch = Stretch.Fill };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(image, "承認対象の来訪者用背景の全画像");
        var scroll = new ScrollViewer
        {
            Content = image, Width = Math.Clamp(dialog.XamlRoot.Size.Width - 128, 240, 680),
            Height = Math.Clamp(dialog.XamlRoot.Size.Height - 320, 120, 440), ZoomMode = ZoomMode.Enabled, MaxZoomFactor = 8,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Enabled
        };
        var whole = new Button { Content = "画像全体" };
        var actual = new Button { Content = "原寸で確認" };
        void Display(bool original)
        {
            var scale = original ? 1 / dialog.XamlRoot.RasterizationScale
                : Math.Min(scroll.Width / bitmap.PixelWidth, scroll.Height / bitmap.PixelHeight);
            image.Width = bitmap.PixelWidth * scale;
            image.Height = bitmap.PixelHeight * scale;
            scroll.ChangeView(0, 0, 1, true);
            if (original) dialog.IsPrimaryButtonEnabled = true;
        }
        whole.Click += (_, _) => Display(false);
        actual.Click += (_, _) => Display(true);
        scroll.Loaded += (_, _) => Display(false);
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
        var bitmap = await RenderPageAsync(document, 0, 1200, cancellationToken);
        var dialog = interaction.Dialog("案内PDFを確認してください", string.Empty);
        dialog.Resources["ContentDialogMaxWidth"] = 1040d;
        dialog.Content = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "目的の墓所、入口と矢印、紙面の見やすさを確認してください。", TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap },
                new Image { Source = bitmap, Stretch = Stretch.Uniform, MaxWidth = Math.Clamp(dialog.XamlRoot.Size.Width - 128, 240, 960),
                    MaxHeight = Math.Clamp(dialog.XamlRoot.Size.Height - 256, 120, 560) }
            }
        };
        dialog.PrimaryButtonText = "確認して保存先を選択";
        dialog.CloseButtonText = "キャンセル";
        return await WorkspaceInteraction.ShowAsync(dialog, result => result == ContentDialogResult.Primary, cancellationToken);
    }

    private static async Task<BitmapImage> RenderPageAsync(PdfDocument document, uint index, uint width, CancellationToken cancellationToken)
    {
        using var page = document.GetPage(index);
        using var imageStream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(imageStream, new PdfPageRenderOptions { DestinationWidth = width }).AsTask(cancellationToken);
        imageStream.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(imageStream).AsTask(cancellationToken);
        return bitmap;
    }

    public async ValueTask<(string Name, byte[] Bytes)?> ChooseCsvAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var picker = new FileOpenPicker(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(getWindowHandle()));
        picker.FileTypeFilter.Add(".csv");
        var selected = await picker.PickSingleFileAsync().AsTask(cancellationToken);
        if (selected is null) return null;
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(Path.GetExtension(selected.Path), ".csv", StringComparison.OrdinalIgnoreCase))
            throw new UseCaseException("CSV_EXTENSION", "拡張子が.csvのファイルを選択してください。");
        await using var stream = new FileStream(selected.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length is 0 or > Danka.NET.Application.Import.CsvImportService.MaxFileBytes)
            throw new UseCaseException("CSV_SIZE", "データのある32 MiB以内のCSVを選択してください。");
        var bytes = new byte[checked((int)stream.Length)];
        try
        {
            await stream.ReadExactlyAsync(bytes, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return (Path.GetFileName(selected.Path), bytes);
        }
        catch { CryptographicOperations.ZeroMemory(bytes); throw; }
    }

    public async ValueTask<PickedImage?> ChooseImageAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var picker = new FileOpenPicker(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(getWindowHandle()));
        picker.FileTypeFilter.Add(".png"); picker.FileTypeFilter.Add(".jpg"); picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".pdf");
        var selected = await picker.PickSingleFileAsync().AsTask(cancellationToken);
        if (selected is null) return null;
        await using var stream = new FileStream(selected.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length is 0 or > MapImageService.MaxFileBytes) throw new UseCaseException("MAP_IMAGE_INVALID", "64MiB以下のPNG、JPEG、PDFを選択してください。");
        if (Path.GetExtension(selected.Path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return await PickMapPageAsync(stream, Path.GetFileNameWithoutExtension(selected.Path), cancellationToken);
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
        var selected = await picker.PickSaveFileAsync().AsTask(cancellationToken);
        return selected?.Path;
    }
}
