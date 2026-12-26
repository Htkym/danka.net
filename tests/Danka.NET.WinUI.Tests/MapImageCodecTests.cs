using Danka.NET.Application.Common;
using Danka.NET.UI.WinUI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PdfSharp.Drawing;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Danka.NET.WinUI.Tests;

[TestClass]
[DoNotParallelize]
public sealed class MapImageCodecTests
{
    [TestMethod]
    public async Task SelectedPdfPageBecomesOnlyPixelsAtPrintResolution()
    {
        using var memory = new MemoryStream();
        using (var source = new PdfSharp.Pdf.PdfDocument())
        {
            source.Info.Author = "PRIVATE_FIXTURE_AUTHOR";
            source.AddPage();
            var page = source.AddPage();
            page.Width = XUnit.FromPoint(288);
            page.Height = XUnit.FromPoint(432);
            using (var graphics = XGraphics.FromPdfPage(page)) graphics.DrawRectangle(XBrushes.Red, 20, 20, 50, 50);
            source.Save(memory, false);
        }
        memory.Position = 0;
        using var stream = memory.AsRandomAccessStream();
        var pdf = await MapPdfPage.OpenAsync(stream, default);
        Assert.AreEqual(2u, pdf.PageCount);
        var preview = await MapPdfPage.RenderAsync(pdf, 2, true, default);
        var codec = new MapImageCodec();
        Assert.IsTrue((await codec.DecodeAsync(preview, default)).Height is >= 895 and <= 900);
        var png = await MapPdfPage.RenderAsync(pdf, 2, false, default);
        var decoded = await codec.DecodeAsync(png, default);
        Assert.AreEqual("image/png", decoded.OriginalMediaType);
        Assert.IsTrue(decoded.Width is >= 1195 and <= 1200);
        Assert.IsTrue(decoded.Height is >= 1795 and <= 1800);
        Assert.AreEqual(-1, png.AsSpan().IndexOf("PRIVATE_FIXTURE_AUTHOR"u8));
        try { await MapPdfPage.RenderAsync(pdf, 3, false, default); Assert.Fail("Unexpected page accepted."); }
        catch (UseCaseException error) { Assert.AreEqual("MAP_PDF_INVALID", error.Code); }
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { await MapPdfPage.RenderAsync(pdf, 2, false, cancelled.Token); Assert.Fail("Cancelled page converted."); }
        catch (OperationCanceledException) { }
    }

    [TestMethod]
    public async Task NativePngAndJpegConversionRemovesHiddenPixelsMetadataAndAppliesOrientation()
    {
        var codec = new MapImageCodec();
        var png = await EncodeAsync(false);
        var converted = await codec.DecodeAsync(png, default);
        Assert.AreEqual("image/png", converted.OriginalMediaType);
        using (var stream = new InMemoryRandomAccessStream())
        using (var writer = stream.AsStreamForWrite())
        {
            await writer.WriteAsync(converted.PngBytes); await writer.FlushAsync(); stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var provider = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            CollectionAssert.AreEqual(new byte[] { 255, 255, 255, 255 }, provider.DetachPixelData());
        }

        var jpeg = await EncodeAsync(true);
        var rotated = await codec.DecodeAsync(jpeg, default);
        Assert.AreEqual("image/jpeg", rotated.OriginalMediaType);
        Assert.AreEqual(2, rotated.OriginalWidth); Assert.AreEqual(1, rotated.OriginalHeight);
        Assert.AreEqual(1, rotated.Width); Assert.AreEqual(2, rotated.Height);
        using (var stream = new InMemoryRandomAccessStream())
        using (var writer = stream.AsStreamForWrite())
        {
            await writer.WriteAsync(rotated.PngBytes); await writer.FlushAsync(); stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            Assert.AreEqual(1u, decoder.PixelWidth); Assert.AreEqual(2u, decoder.PixelHeight);
            Assert.AreEqual(decoder.PixelWidth, decoder.OrientedPixelWidth);
            var metadata = await decoder.BitmapProperties.GetPropertiesAsync((string[])["System.Comment", "System.Photo.Orientation"]);
            Assert.IsFalse(metadata.TryGetValue("System.Comment", out var comment) && comment.Value?.ToString()?.Contains("PRIVATE_FIXTURE_COMMENT", StringComparison.Ordinal) == true);
        }
        try { await codec.DecodeAsync("%PDF-fixture"u8.ToArray(), default); Assert.Fail("PDF input must be rejected."); }
        catch (UseCaseException exception) { Assert.AreEqual("MAP_IMAGE_INVALID", exception.Code); }
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { await codec.DecodeAsync(png, cancelled.Token); Assert.Fail("Cancelled input must not be converted."); }
        catch (OperationCanceledException) { }
    }

    private static async Task<byte[]> EncodeAsync(bool jpeg)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(jpeg ? BitmapEncoder.JpegEncoderId : BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, jpeg ? 2u : 1u, 1, 96, 96,
            jpeg ? [0, 0, 255, 255, 0, 255, 0, 255] : [0, 0, 255, 0]);
        if (jpeg)
            await encoder.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet
            {
                ["System.Photo.Orientation"] = new BitmapTypedValue((ushort)6, PropertyType.UInt16),
                ["System.Comment"] = new BitmapTypedValue("PRIVATE_FIXTURE_COMMENT", PropertyType.String)
            });
        await encoder.FlushAsync(); stream.Seek(0);
        var bytes = new byte[(int)stream.Size];
        using var reader = stream.AsStreamForRead();
        await reader.ReadExactlyAsync(bytes);
        return bytes;
    }
}
