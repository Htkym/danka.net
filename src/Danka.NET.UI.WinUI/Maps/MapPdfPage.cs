using System.Security.Cryptography;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Common;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Danka.NET.UI.WinUI;

internal static class MapPdfPage
{
    internal static async Task<PdfDocument> OpenAsync(IRandomAccessStream input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var document = await PdfDocument.LoadFromStreamAsync(input).AsTask(token).ConfigureAwait(false);
            return document.PageCount > 0 ? document : throw Invalid();
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException or UseCaseException)) { throw Invalid(); }
    }

    internal static async Task<byte[]> RenderAsync(PdfDocument document, uint number, bool preview, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (number == 0 || number > document.PageCount) throw Invalid();
        try
        {
            using var page = document.GetPage(number - 1);
            var width = (double)page.Size.Width;
            var height = (double)page.Size.Height;
            if (!double.IsFinite(width + height) || width <= 0 || height <= 0) throw Invalid();
            var longest = preview ? 900 : MapImageService.MaxDimension;
            var scale = Math.Min(300d / 96, Math.Min(longest / Math.Max(width, height), Math.Sqrt(MapImageService.MaxPixels / (width * height))));
            var w = (int)Math.Floor(width * scale);
            var h = (int)Math.Floor(height * scale);
            if (!MapImageService.ValidDimensions(w, h)) throw Invalid();
            using var probe = new InMemoryRandomAccessStream();
            var options = new PdfPageRenderOptions
            {
                BitmapEncoderId = BitmapEncoder.PngEncoderId, IsIgnoringHighContrast = true,
                DestinationWidth = 96, DestinationHeight = 96
            };
            await page.RenderToStreamAsync(probe, options).AsTask(token).ConfigureAwait(false);
            probe.Seek(0);
            var pixelSize = await BitmapDecoder.CreateAsync(probe).AsTask(token).ConfigureAwait(false);
            options.DestinationWidth = (uint)(w * 96L / pixelSize.PixelWidth);
            options.DestinationHeight = (uint)(h * 96L / pixelSize.PixelHeight);
            if (options.DestinationWidth == 0 || options.DestinationHeight == 0) throw Invalid();
            using var output = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(output, options).AsTask(token).ConfigureAwait(false);
            if (output.Size is 0 or > MapImageService.MaxFileBytes) throw Invalid();
            output.Seek(0);
            var png = new byte[(int)output.Size];
            try
            {
                using var reader = output.AsStreamForRead();
                await reader.ReadExactlyAsync(png, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return png;
            }
            catch { CryptographicOperations.ZeroMemory(png); throw; }
        }
        catch (Exception e) when (e is not (OperationCanceledException or OutOfMemoryException or UseCaseException)) { throw Invalid(); }
    }

    private static UseCaseException Invalid() => new("MAP_PDF_INVALID", "PDFのページを画像に変換できません。ページ数、用紙サイズ、パスワード保護の有無を確認してください。");
}
