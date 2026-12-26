using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Maps;
using Danka.NET.Infrastructure.Pdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.PdfFonts;

namespace Danka.NET.Infrastructure.Tests.Pdf;

public sealed class GuidePdfRendererTests
{
    private const string PrivatePngText = "PRIVATE_PNG_TEXT_CHUNK_FIXTURE";

    [Fact, Trait("Acceptance", "T-PDF-01")]
    public void DestinationHighlightIsAboveOverlappingOrdinaryShapes()
    {
        var selected = Guid.NewGuid();
        var guide = new VisitorGuide(100, 80,
            [new(selected, new MapRectangle(20, 20, 30, 20)), new(Guid.NewGuid(), new MapRectangle(0, 0, 100, 80))], selected);
        var bytes = new GuidePdfRenderer().Render(guide);
        File.WriteAllBytes(Path.Combine(CreateArtifactDirectory(), "visitor-guide-overlap.pdf"), bytes);
        using var document = PdfDocument.Open(bytes);
        var paths = document.GetPage(1).Paths;
        var final = paths.Last(path => path.IsStroked);
        Assert.NotNull(final.StrokeColor);
        var color = final.StrokeColor.ToRGBValues();
        Assert.Equal(1, color.r); Assert.Equal(0, color.g); Assert.Equal(0, color.b);
        Assert.Single(paths, path => path.IsStroked && path.StrokeColor?.ToRGBValues() == (1d, 0d, 0d));
    }

    [Fact, Trait("Acceptance", "T-PDF-01"), Trait("Acceptance", "T-PDF-04"), Trait("Acceptance", "T-PDF-05")]
    public void RendersOneLandscapeA4PageWithOnlyFixedTextAndSafeMetadata()
    {
        var bytes = new GuidePdfRenderer().Render(CreateGuide());
        Assert.InRange(bytes.Length, 1, 150_000);
        File.WriteAllBytes(Path.Combine(CreateArtifactDirectory(), "visitor-guide.pdf"), bytes);

        using var document = PdfDocument.Open(bytes);
        var page = Assert.Single(document.GetPages());
        Assert.InRange(page.Width, 841, 842);
        Assert.InRange(page.Height, 595, 596);
        Assert.Equal("墓所案内赤い枠が目的の墓所です入口", page.Text.Replace("\r", string.Empty).Replace("\n", string.Empty));
        Assert.Contains("墓所案内", page.Text, StringComparison.Ordinal);
        Assert.Contains("赤い枠が目的の墓所です", page.Text, StringComparison.Ordinal);
        Assert.Contains("入口", page.Text, StringComparison.Ordinal);
        Assert.Equal("墓所案内", document.Information.Title);
        Assert.Equal("Danka.NET", document.Information.Creator);
        Assert.True(string.IsNullOrEmpty(document.Information.Author));
        Assert.True(string.IsNullOrEmpty(document.Information.Subject));
        Assert.True(string.IsNullOrEmpty(document.Information.Keywords));
        var letters = page.Letters ?? throw new InvalidOperationException("PDF text was not available.");
        Assert.NotEmpty(letters);
        Assert.All(letters, letter => Assert.False(string.IsNullOrEmpty(letter.FontName)));
        Assert.All(letters, letter =>
        {
            var font = letter.GetFont() ?? throw new InvalidOperationException("PDF font was not available.");
            Assert.Contains("Composite", font.GetType().FullName ?? string.Empty, StringComparison.Ordinal);
        });
        AssertEmbeddedFontProgram(letters[0].GetFont() ?? throw new InvalidOperationException("PDF font was not available."));
        Assert.False(document.Advanced.TryGetEmbeddedFiles(out var attachments));
        Assert.True(attachments is null || attachments.Count == 0);
        Assert.Empty(page.GetAnnotations());
    }

    [Fact, Trait("Acceptance", "T-PDF-04")]
    public void RendersApprovedPngWithoutCarryingItsTextChunkIntoThePdf()
    {
        var guide = CreateGuide() with { Background = new VisitorGuideBackground(CreatePngWithText(PrivatePngText), 1, new MapPoint(0, 0)) };
        var bytes = new GuidePdfRenderer().Render(guide);
        using var document = PdfDocument.Open(bytes);
        var page = document.GetPage(1);
        Assert.Equal(1, page.NumberOfImages);
        var image = Assert.Single(page.GetImages());
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(PrivatePngText), image.RawBytes.ToArray());
        Assert.True(image.TryGetPng(out var decodedPng));
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(PrivatePngText), decodedPng);
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(PrivatePngText), bytes);
        Assert.DoesNotContain(PrivatePngText, page.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsCorruptPngChunksAndExtraRows()
    {
        var corrupt = CreatePngWithText(PrivatePngText);
        corrupt[^13] ^= 1;
        foreach (var png in new[] { corrupt, CreatePngWithText(PrivatePngText, extraRow: true) })
        {
            var guide = CreateGuide() with { Background = new VisitorGuideBackground(png, 1, new MapPoint(0, 0)) };
            Assert.Throws<InvalidDataException>(() => new GuidePdfRenderer().Render(guide));
        }
    }

    [Fact]
    public void RejectsInvalidGeometryAndBackgroundInputs()
    {
        var renderer = new GuidePdfRenderer();
        Assert.Throws<ArgumentException>(() => renderer.Render(CreateGuide() with { SelectedShapeId = Guid.NewGuid() }));
        Assert.Throws<ArgumentException>(() => renderer.Render(CreateGuide() with { CanvasWidth = double.NaN }));
        var identifier = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => renderer.Render(new VisitorGuide(100, 80, [new VisitorGuideShape(identifier, new MapRectangle(0, 0, 101, 1))], identifier)));
        Assert.Throws<ArgumentException>(() => renderer.Render(CreateGuide() with { ArrowStart = new MapPoint(1, 1), ArrowEnd = null }));
        Assert.Throws<InvalidDataException>(() => renderer.Render(CreateGuide() with { Background = new VisitorGuideBackground("not-a-png"u8.ToArray(), 1, new MapPoint(0, 0)) }));
        var malformed = CreatePngWithText(PrivatePngText)[..33];
        Assert.Throws<InvalidDataException>(() => renderer.Render(CreateGuide() with { Background = new VisitorGuideBackground(malformed, 1, new MapPoint(0, 0)) }));
        var oversizedPixels = CreatePngWithText(PrivatePngText);
        BinaryPrimitives.WriteUInt32BigEndian(oversizedPixels.AsSpan(16, 4), 4097);
        BinaryPrimitives.WriteUInt32BigEndian(oversizedPixels.AsSpan(20, 4), 4097);
        Assert.Throws<InvalidDataException>(() => renderer.Render(CreateGuide() with { Background = new VisitorGuideBackground(oversizedPixels, 1, new MapPoint(0, 0)) }));
        var oversized = new byte[64 * 1024 * 1024 + 1];
        Assert.Throws<InvalidDataException>(() => renderer.Render(CreateGuide() with { Background = new VisitorGuideBackground(oversized, 1, new MapPoint(0, 0)) }));
    }

    [Fact]
    public void RejectsTransformsThatCannotBeRepresentedAndKeepsEdgeEntranceLabelsOnTheMap()
    {
        var renderer = new GuidePdfRenderer();
        var identifier = Guid.NewGuid();
        var tinyCanvas = new VisitorGuide(double.Epsilon, double.Epsilon, [new VisitorGuideShape(identifier, new MapRectangle(0, 0, double.Epsilon, double.Epsilon))], identifier);
        Assert.Throws<ArgumentException>(() => renderer.Render(tinyCanvas));
        Assert.Throws<InvalidDataException>(() => renderer.Render(CreateGuide() with { Background = new VisitorGuideBackground(CreatePngWithText(PrivatePngText), double.MaxValue, new MapPoint(0, 0)) }));
        Assert.Throws<InvalidDataException>(() => renderer.Render(CreateGuide() with { Background = new VisitorGuideBackground(CreatePngWithText(PrivatePngText), 1, new MapPoint(double.MaxValue, 0)) }));
        var collapsedArrowId = Guid.NewGuid();
        var collapsedArrow = new VisitorGuide(double.MaxValue / 2, 1, [new VisitorGuideShape(collapsedArrowId, new MapRectangle(0, 0, 1, 1))], collapsedArrowId, ArrowStart: new MapPoint(0, 0), ArrowEnd: new MapPoint(1, 0));
        Assert.Throws<ArgumentException>(() => renderer.Render(collapsedArrow));
        Assert.Throws<ArgumentException>(() => renderer.Render(collapsedArrow with { ArrowStart = null, ArrowEnd = null }));
        foreach (var entrance in new[] { new MapPoint(100, 0), new MapPoint(0, 0), new MapPoint(100, 80), new MapPoint(0, 80) })
        {
            var bytes = renderer.Render(CreateGuide() with { Entrance = entrance, ArrowStart = null, ArrowEnd = null });
            using var document = PdfDocument.Open(bytes);
            var page = document.GetPage(1);
            var scale = Math.Min((page.Width - 72) / 100, (page.Height - 132) / 80);
            var left = 36 + (page.Width - 72 - 100 * scale) / 2;
            var top = 96 + (page.Height - 132 - 80 * scale) / 2;
            var labels = page.Letters.TakeLast(2).ToArray();
            Assert.Equal("入口", string.Concat(labels.Select(letter => letter.Value)));
            Assert.All(labels, letter =>
            {
                Assert.InRange(letter.BoundingBox.Left, left - 0.1, left + 100 * scale + 0.1);
                Assert.InRange(letter.BoundingBox.Right, left - 0.1, left + 100 * scale + 0.1);
                Assert.InRange(letter.BoundingBox.Top, page.Height - top - 80 * scale - 0.1, page.Height - top + 0.1);
                Assert.InRange(letter.BoundingBox.Bottom, page.Height - top - 80 * scale - 0.1, page.Height - top + 0.1);
            });
            if (entrance == new MapPoint(100, 0)) File.WriteAllBytes(Path.Combine(CreateArtifactDirectory(), "visitor-guide-edge.pdf"), bytes);
        }
    }

    [Fact]
    public void ObservesCancellationAndParallelInitialRendering()
    {
        var renderer = new GuidePdfRenderer();
        Assert.Throws<OperationCanceledException>(() => renderer.Render(CreateGuide(), new CancellationToken(true)));
        var failures = new List<Exception>();
        Parallel.For(0, 8, _ =>
        {
            try { Assert.NotEmpty(renderer.Render(CreateGuide())); }
            catch (Exception exception) { lock (failures) failures.Add(exception); }
        });
        Assert.Empty(failures);
    }

    private static VisitorGuide CreateGuide()
    {
        var selected = Guid.NewGuid();
        return new VisitorGuide(
            100, 80,
            [new VisitorGuideShape(Guid.NewGuid(), new MapRectangle(0, 0, 30, 20)), new VisitorGuideShape(selected, new MapRectangle(40, 20, 40, 30))],
            selected,
            Entrance: new MapPoint(2, 70), ArrowStart: new MapPoint(5, 65), ArrowEnd: new MapPoint(35, 45));
    }

    internal static byte[] CreatePngWithText(string text, bool extraRow = false, byte red = 0x20)
    {
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        AppendChunk(output, "IHDR"u8, [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
        AppendChunk(output, "tEXt"u8, Encoding.Latin1.GetBytes("Comment\0" + text));
        using (var compressed = new MemoryStream())
        {
            using (var stream = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                stream.Write([0, red, 0x80, 0xC0]);
                if (extraRow) stream.Write([0, 0x20, 0x80, 0xC0]);
            }
            AppendChunk(output, "IDAT"u8, compressed.ToArray());
        }
        AppendChunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    private static void AppendChunk(Stream output, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        output.Write(length);
        output.Write(type);
        output.Write(data);
        var checksumData = GC.AllocateUninitializedArray<byte>(type.Length + data.Length);
        type.CopyTo(checksumData);
        data.CopyTo(checksumData.AsSpan(type.Length));
        BinaryPrimitives.WriteUInt32BigEndian(length, ComputeCrc32(checksumData));
        output.Write(length);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> value)
    {
        var crc = uint.MaxValue;
        foreach (var item in value)
        {
            crc ^= item;
            for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xEDB88320u);
        }
        return ~crc;
    }

    private static void AssertEmbeddedFontProgram(IFont font)
    {
        var cidFont = ReadProperty(font, "CidFont");
        var descriptor = ReadProperty(cidFont, "Descriptor");
        var fontProgram = ReadProperty(descriptor, "FontFile");
        Assert.Equal("TrueType", ReadProperty(fontProgram, "FileType").ToString());
    }

    private static object ReadProperty(object value, string name) =>
        value.GetType().GetProperty(name)?.GetValue(value) ?? throw new InvalidOperationException("PDF structure was incomplete.");

    internal static string CreateArtifactDirectory()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "danka.net.slnx")))
            root = root.Parent ?? throw new InvalidOperationException("Repository root was not found.");
        var path = Path.Combine(root.FullName, "artifacts", "pdf-tests");
        Directory.CreateDirectory(path);
        return path;
    }
}
