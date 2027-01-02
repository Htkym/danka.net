using System.Drawing.Printing;
using Danka.NET.Application.Common;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Danka.NET.UI.WinUI;

internal static class ReportPrinter
{
    internal static async Task PrintAsync(PrintDocument job, string path, CancellationToken token)
    {
        if (!job.PrinterSettings.IsValid || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UseCaseException("PRINT_UNAVAILABLE", "PDFは保存済みです。印刷先と保存先を確認してください。");
        using var file = File.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        await PrintAsync(job, stream, "PDFは保存済みです。", token).ConfigureAwait(false);
    }

    internal static async Task PrintAsync(PrintDocument job, ReadOnlyMemory<byte> bytes, CancellationToken token)
    {
        if (!job.PrinterSettings.IsValid)
            throw new UseCaseException("PRINT_UNAVAILABLE", "印刷先を確認してください。");
        using var stream = new InMemoryRandomAccessStream();
        using var writer = stream.AsStreamForWrite();
        await writer.WriteAsync(bytes, token).ConfigureAwait(false);
        await writer.FlushAsync(token).ConfigureAwait(false);
        stream.Seek(0);
        await PrintAsync(job, stream, "", token).ConfigureAwait(false);
    }

    private static async Task PrintAsync(PrintDocument job, IRandomAccessStream stream, string prefix, CancellationToken token)
    {
        var pdf = await PdfDocument.LoadFromStreamAsync(stream).AsTask(token).ConfigureAwait(false);
        using var first = pdf.GetPage(0);
        var width = Math.Min(first.Size.Width, first.Size.Height) * 100 / 96;
        var height = Math.Max(first.Size.Width, first.Size.Height) * 100 / 96;
        var paper = job.PrinterSettings.PaperSizes.Cast<PaperSize>().FirstOrDefault(size =>
            Math.Abs(size.Width - width) < 3 && Math.Abs(size.Height - height) < 3);
        if (paper is null) throw new UseCaseException("PRINT_PAPER_UNAVAILABLE", prefix + "選択したプリンターでは帳票の用紙サイズを使用できません。");
        job.DefaultPageSettings.PaperSize = paper;
        job.DefaultPageSettings.Landscape = first.Size.Width > first.Size.Height;
        uint index = 0;
        job.PrintPage += (_, args) =>
        {
            token.ThrowIfCancellationRequested();
            using var page = pdf.GetPage(index++);
            using var output = new InMemoryRandomAccessStream();
            var options = new PdfPageRenderOptions { DestinationWidth = (uint)Math.Round(page.Size.Width * 300 / 96) };
            page.RenderToStreamAsync(output, options).AsTask(token).GetAwaiter().GetResult();
            output.Seek(0);
            using var pixels = output.AsStreamForRead();
            using var image = System.Drawing.Image.FromStream(pixels);
            token.ThrowIfCancellationRequested();
            args.Graphics!.DrawImage(image, -args.PageSettings.HardMarginX, -args.PageSettings.HardMarginY,
                args.PageBounds.Width, args.PageBounds.Height);
            args.HasMorePages = index < pdf.PageCount;
        };
        token.ThrowIfCancellationRequested();
        job.Print();
    }
}
