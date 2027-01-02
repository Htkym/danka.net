using Danka.NET.Application.Common;
using Danka.NET.Domain.Tables;
using Danka.NET.Infrastructure.Pdf;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using ParsedPdf = UglyToad.PdfPig.PdfDocument;

namespace Danka.NET.Infrastructure.Tests.Pdf;

public sealed class SystemFontCatalogTests
{
    [Theory]
    [InlineData("yumin.ttf", "游明朝")]
    [InlineData("msmincho.ttc", "ＭＳ 明朝")]
    [InlineData("msmincho.ttc", "ＭＳ Ｐ明朝")]
    [InlineData("BIZ-UDMinchoM.ttc", "BIZ UD明朝")]
    [InlineData("HGRGY.TTC", "HG行書体")]
    public void InstalledJapaneseFacesCanBeSelectedAndSubsetInPdf(string file, string name)
    {
        if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file))) return;
        Assert.Contains(name, SystemFontCatalog.Families);
        List<string> warnings = [];
        using var pdf = Render(name, "令和九年年回表", warnings);
        Assert.Empty(warnings);
        var page = pdf.GetPage(1);
        Assert.Equal("令和九年年回表", page.Text);
        Assert.All(page.Letters, l => Assert.DoesNotContain("Droid", l.FontName));
    }

    [Fact]
    public void MissingFamilyWarnsAndFallsBackWithoutDiscardingTheText()
    {
        List<string> warnings = [];
        using var pdf = Render("別のPCの書体", "戒名、俗名。", warnings);
        Assert.Contains("別のPCの書体", Assert.Single(warnings));
        Assert.Equal("戒名、俗名。", pdf.GetPage(1).Text);
    }

    [Fact]
    public void OnlyUnavailableCharactersUseTheSubstituteAndUnknownSequencesAreRejected()
    {
        if (!SystemFontCatalog.Families.Contains("HG行書体") || !SystemFontCatalog.Families.Contains("游明朝")) return;
        List<string> warnings = [];
        using var pdf = Render("HG行書体", "山𠮷田𠮷", warnings);
        Assert.Contains("2 文字", Assert.Single(warnings));
        var letters = pdf.GetPage(1).Letters;
        Assert.Equal(4, letters.Count);
        Assert.NotEqual(letters[0].FontName, letters[1].FontName);
        Assert.Equal(letters[0].FontName, letters[2].FontName);
    }

    [Fact]
    public void ARegisteredVariationIsPrintedAsOneGlyph()
    {
        if (!SystemFontCatalog.Families.Contains("ＭＳ 明朝")) return;
        using var pdf = Render("ＭＳ 明朝", "倦\U000E0100", []);
        Assert.Equal("倦", Assert.Single(pdf.GetPage(1).Letters).Value);
    }

    [Theory]
    [InlineData("\U0010ffff")]
    [InlineData("院\U000E01ef")]
    public void RejectsUnavailableGlyphsWithoutExposingWholeNames(string suffix)
    {
        var error = Assert.Throws<UseCaseException>(() => Render(null, "架空名" + suffix, []));
        Assert.Equal("PDF_MISSING_GLYPH", error.Code);
        Assert.DoesNotContain("架空名", error.Message);
    }

    [Fact]
    public void LongNamesWrapFromRightToLeftAndPunctuationRotates()
    {
        using var pdf = Render(null, "清蓮院釋妙光大姉（長名）", []);
        var letters = pdf.GetPage(1).Letters;
        Assert.True(letters.First().BoundingBox.Left > letters.Last().BoundingBox.Left);
        var paren = letters.First(l => l.Value == "（");
        Assert.True(Math.Abs(paren.EndBaseLine.Y - paren.StartBaseLine.Y) > 0.5);
        var error = Assert.Throws<UseCaseException>(() => Render(null, new string('寺', 150), []));
        Assert.Equal("PDF_TEXT_OVERFLOW", error.Code);
    }

    [Fact]
    public void InvalidCollectionLengthsAreRejectedBeforeAllocation()
    {
        using var truncated = new MemoryStream("ttcf\0\u0001\0\0\u007f\u007f\u007f\u007f"u8.ToArray());
        Assert.Throws<InvalidDataException>(() => TrueTypeFace.Offsets(truncated));
    }

    private static ParsedPdf Render(string? name, string value, List<string> warnings)
    {
        var painter = new VerticalTextPainter(name, FallbackFontStyle.Mincho, warnings);
        using var document = new PdfDocument();
        using (var canvas = XGraphics.FromPdfPage(document.AddPage()))
            painter.Draw(canvas, value, new XRect(40, 40, 80, 160), 24, XBrushes.Black, bold: true);
        using var stream = new MemoryStream();
        document.Save(stream, false);
        return ParsedPdf.Open(stream.ToArray());
    }
}
