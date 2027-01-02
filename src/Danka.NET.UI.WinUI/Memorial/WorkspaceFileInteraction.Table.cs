using Danka.NET.Application.Tables;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Danka.NET.UI.WinUI;

public sealed partial class WorkspaceFileInteraction
{
    internal static async Task<(BitmapImage Image, uint Page, uint Count)> TablePageAsync(
        TablePdfPreview preview, uint index, CancellationToken ct)
    {
        using var input = new InMemoryRandomAccessStream();
        using var writer = input.AsStreamForWrite();
        await writer.WriteAsync(preview.PdfBytes, ct);
        await writer.FlushAsync(ct);
        input.Seek(0);
        var document = await PdfDocument.LoadFromStreamAsync(input).AsTask(ct);
        if (document.PageCount == 0) throw new InvalidDataException();
        index = Math.Min(index, document.PageCount - 1);
        var bitmap = await RenderPageAsync(document, index, 2000, ct);
        return (bitmap, index, document.PageCount);
    }
}
