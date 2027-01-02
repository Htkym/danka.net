using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Genealogy;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Tables;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Tables;
using Danka.NET.Infrastructure.Pdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Geometry;

namespace Danka.NET.Infrastructure.Tests.Pdf;

public sealed class ReportPdfRendererTests
{
    private static readonly RegisterEntry Original = new(Guid.NewGuid(), 1, "髙﨑（ケーイ）久美", "清蓮院釋妙光",
        new() { RawText = "慶応三年霜月吉日" }, "行年", "八十歳");

    [Fact]
    public void WallScrollKeepsRightToLeftBandsAndContinuesWithoutRepeatingTheTitle()
    {
        var definition = TableTemplates.Default("nenkaibyou");
        var longName = "清蓮院釋妙光大姉慈雲院普照清信大姉";
        var table = new TablePdf("令和九年　年回表", definition, [],
        [
            new("百回忌", "昭和三年",
            [
                Entry("白雲清心大姉", "二月六日", "佐藤花子"),
                Entry("瑞雲院和光居士", "八月十三日", "山田一郎"),
                Entry("緑風院光明大姉", "九月二十一日", "鈴木春子"),
                Entry("惠雲院圓心居士", "十月十日", "加藤太郎"),
                Entry("千樹院和順大姉", "十一月十八日", "山田ミヨ"),
                Entry("長壽院道心居士", "十二月二十九日", "伊藤進"),
                Entry("春風院慈光大姉", "十二月三十日", "山下洋子")
            ]),
            new("五十回忌", "昭和五十三年", [Entry(longName, "一月四日", "山田千代")]),
            new("三十七回忌", "平成三年", [Entry("春光院妙心大姉", "三月一日", "鈴木千代")]),
            new("三十三回忌", "平成七年", [Entry("梅香院善光居士", "五月七日", "小林春夫")])
        ]);
        using var document = Render(table, "nenkaibyou");
        Assert.Equal("表作成", document.Information.Title);
        Assert.Equal(2, document.NumberOfPages);
        var first = document.GetPage(1);
        var next = document.GetPage(2);
        Assert.StartsWith("令和九年年回表百回忌昭和三年白雲清心大姉二月六日佐藤花子", first.Text);
        Assert.EndsWith("十二月三十日山下洋子", first.Text);
        Assert.StartsWith("五十回忌昭和五十三年" + longName, next.Text);
        Assert.Contains("三十七回忌平成三年", next.Text);
        Assert.Contains("三十三回忌平成七年", next.Text);
        Assert.DoesNotContain("年回表", next.Text);
        var label = first.Letters.Single(g => g.Value == "百").BoundingBox;
        var upper = first.Letters.Single(g => g.Value == "白").BoundingBox;
        var date = first.Letters.First(g => g.Value == "月").BoundingBox;
        var name = first.Letters.Single(g => g.Value == "佐").BoundingBox;
        Assert.True(label.Left > upper.Right && upper.Bottom > date.Top && date.Left > name.Right);
        var wrapped = next.Letters.Skip(next.Text.IndexOf(longName, StringComparison.Ordinal)).Take(longName.Length).ToArray();
        Assert.True(wrapped.First().BoundingBox.Left > wrapped.Last().BoundingBox.Right);
        Assert.All(wrapped, glyph => Assert.True(glyph.BoundingBox.Bottom > next.Height * 0.33));

        static TableRow Entry(string dharma, string date, string name) => new(Guid.NewGuid(), name, [dharma, date, name]);
    }

    [Theory]
    [InlineData(TablePaperSize.A4, 210, 297, WritingDirection.Vertical)]
    [InlineData(TablePaperSize.B4, 257, 364, WritingDirection.Horizontal)]
    [InlineData(TablePaperSize.A3, 297, 420, WritingDirection.Vertical)]
    [InlineData(TablePaperSize.B5, 182, 257, WritingDirection.Horizontal)]
    public void ManualGridMaintainsSelectionOrderAcrossPaperSizes(TablePaperSize paper, int shortEdge, int longEdge, WritingDirection direction)
    {
        var vertical = direction == WritingDirection.Vertical;
        var definition = TableTemplates.Default("manual-vertical");
        definition = definition with
        {
            Layout = definition.Layout with { WritingDirection = direction },
            Page = definition.Page with
            {
                PaperSize = paper, ColumnsPerPage = 4,
                Orientation = vertical ? TableOrientation.Landscape : TableOrientation.Portrait
            }
        };
        var entries = new[] { "山田春夫", "佐藤夏子", "小林秋子", "安藤冬子" };
        var table = new TablePdf("読み上げ表", definition, ["氏名", "読み", "世帯名"],
            [new("", "", entries.Select(name => new TableRow(Guid.NewGuid(), name, [name, "", "架空世帯"])).ToArray())]);
        using var document = Render(table, $"manual-{paper}");
        Assert.Equal(vertical ? 2 : 1, document.NumberOfPages);
        var text = "";
        foreach (var page in document.GetPages())
        {
            Assert.Equal((vertical ? longEdge : shortEdge) * 72 / 25.4, page.Width, 2);
            Assert.Equal((vertical ? shortEdge : longEdge) * 72 / 25.4, page.Height, 2);
            Assert.StartsWith("読み上げ表氏名読み世帯名", page.Text);
            text += page.Text;
        }
        Assert.Equal(entries, entries.OrderBy(name => text.IndexOf(name, StringComparison.Ordinal)));
        Assert.All(entries, name => Assert.Contains(name, text));
    }

    [Fact]
    public void TableDoesNotSilentlyDropAnUnprintableName()
    {
        var table = new TablePdf("年回表", TableTemplates.Default("nenkaibyou"), [],
            [new("", "", [new(Guid.NewGuid(), "", ["架空名\uFFFD", "", ""])])]);
        var error = Assert.Throws<UseCaseException>(() => new ReportPdfRenderer().Render(table));
        Assert.Equal("PDF_MISSING_GLYPH", error.Code);
        Assert.DoesNotContain("架空名", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RegisterPreservesHistoricalCharactersAndRotatesOnlyVerticalPunctuation(bool vertical)
    {
        var entries = Enumerable.Repeat(Original, 4)
            .Append(Original with { SecularName = "齋藤花子", DeathDate = new() { GregorianYear = 1915, Precision = DatePrecision.Year } }).ToArray();
        using var document = Render(new DeathRegisterPdf(vertical, entries));
        var page = Assert.Single(document.GetPages());
        Assert.Equal(vertical, page.Width < page.Height);
        Assert.Contains("戒名・法名", page.Text);
        Assert.Equal(vertical, page.Text.IndexOf("清蓮院釋妙光", StringComparison.Ordinal) < page.Text.IndexOf("髙﨑", StringComparison.Ordinal));
        Assert.Contains("慶応三年霜月吉日", page.Text);
        Assert.Contains("髙﨑（ケーイ）久美", page.Text);
        Assert.Contains("清蓮院釋妙光", page.Text);
        Assert.Contains("行年八十歳", page.Text);
        Assert.Contains("1915年", page.Text);
        Assert.DoesNotContain("1915年1月", page.Text);
        foreach (var glyph in new[] { "ー", "（", "）", "髙" })
        {
            var letter = page.Letters.First(value => value.Value == glyph);
            var rotated = Math.Abs(letter.EndBaseLine.Y - letter.StartBaseLine.Y) > 0.5;
            Assert.Equal(vertical && glyph != "髙", rotated);
        }
    }

    [Fact]
    public void LargeFamiliesKeepCardsAndAdoptionLabelsTogetherAndPrintFullLongNames()
    {
        var longName = string.Concat(Enumerable.Repeat("清蓮院釋妙光大姉", 5));
        var members = Enumerable.Range(1, 17).Select(i => new FamilyMember(Guid.NewGuid(), $"架空第{i:D2}名", "かくう",
            i == 1 ? longName : null, null, null, null, null, null, DateTimeOffset.UnixEpoch, false, false)).ToArray();
        var links = Enumerable.Range(1, 15).Select(i => new FamilyConnection(Guid.NewGuid(), members[i < 10 ? 0 : i - 1].Id,
            members[i].Id, KinshipKind.ParentChild, i == 11 ? LineageKind.Adopted : LineageKind.Standard)).ToArray();
        var layout = FamilyTreeLayout.Calculate(members, links);
        var cards = layout.Cards.Values.Select(c => new FamilyPrintCard(c.X, c.Y, FamilyCardText.Caption(c.Member),
            c.Member.NameRaw, c.Member.ReadingRaw, c.Member.DharmaNameRaw, c.Member.DharmaReadingRaw, FamilyCardText.Dates(c.Member))).ToArray();
        using var document = Render(new FamilyTreePdf("架空山田家", "架空寺院", new(2026, 8, 3),
            cards, layout.Segments, layout.Labels, layout.UnlinkedHeadingY));
        Assert.True(document.NumberOfPages > 2);
        var pages = document.GetPages().ToArray();
        foreach (var page in pages)
        {
            Assert.InRange(page.Width, 841, 842);
            Assert.InRange(page.Height, 595, 596);
            Assert.Contains("架空山田家", page.Text);
            Assert.Contains("2026年8月3日", page.Text);
            Assert.Contains($"{page.Number} 頁", page.Text);
        }
        Assert.Contains("右は 2 頁", pages[0].Text);
        Assert.Contains("左は 1 頁", pages[1].Text);
        var text = string.Concat(pages.Select(page => page.Text));
        foreach (var member in members) Assert.Contains(member.NameRaw, text);
        Assert.Contains(longName, text);
        Assert.Contains(members[11].NameRaw, Assert.Single(pages, p => p.Text.Contains("養子")).Text);
        Assert.Contains(members[^1].NameRaw, Assert.Single(pages, p => p.Text.Contains(FamilyCardText.Unlinked)).Text);
    }

    [Fact]
    public void FamilyTreeRejectsMissingGlyphsEvenBeyondTheCardPreview()
    {
        var name = new string('氏', 80) + "\U000E0100";
        var report = new FamilyTreePdf("架空家", "架空寺院", new(2026, 8, 3),
            [new(0, 0, "代表者", name, null, null, null, "")], [], [], null);
        var error = Assert.Throws<UseCaseException>(() => new ReportPdfRenderer().Render(report));
        Assert.Equal("PDF_MISSING_GLYPH", error.Code);
        Assert.DoesNotContain(name, error.Message);
    }

    [Fact]
    public void YearListRepeatsHeadersAcrossPagesAndRetainsReviewReasons()
    {
        var rows = Enumerable.Range(1, 40).Select(i => new MemorialLine($"試験第{i:D2}名", "清蓮院釋妙光",
            "架空第一世帯・架空第二世帯", i == 40 ? "計算できない記録" : "三回忌", i == 40 ? null : new DateOnly(2026, 8, 3),
            i == 40 ? "没年月日が未確認" : "")).ToArray();
        using var document = Render(new MemorialListPdf(2026, 3, rows));
        Assert.True(document.NumberOfPages > 1);
        Assert.All(document.GetPages(), page =>
        {
            Assert.True(page.Width > page.Height);
            Assert.Contains("年忌対象者一覧", page.Text);
            Assert.Contains("年忌の該当日", page.Text);
            Assert.Contains("俗名戒名・法名", page.Text);
            Assert.Contains("2026年", page.Text);
            Assert.Contains("要確認事項", page.Text);
        });
        var text = string.Concat(document.GetPages().Select(page => page.Text));
        foreach (var row in rows) Assert.Contains(row.SecularName, text);
        Assert.Contains("没年月日が未確認", text);
        Assert.Contains("計算できない記録", text);
    }

    [Fact]
    public void PostcardHasOneRecipientPerSheetAndOmitsPrivateLedgerFields()
    {
        var address = new MemorialAddress(Guid.NewGuid(), "内部世帯名", "山田花子", "123-4567", "架空県見本市架空町一丁目二番地",
            "000-123-456", null, "第一地区", "内部区分");
        using var document = Render(new AddressLabelsPdf([address, address with { RepresentativeName = "田中太郎" }]));
        Assert.Equal(2, document.NumberOfPages);
        var page = document.GetPage(1);
        Assert.InRange(page.Width, 283, 284);
        Assert.InRange(page.Height, 419, 420);
        Assert.Contains("山田花子", page.Text);
        Assert.Contains("様", page.Text);
        Assert.Contains("123-4567", page.Text);
        Assert.Contains("架空県見本市架空町一丁目二番地", page.Text);
        foreach (var text in new[] { "内部世帯名", "000-123-456", "田中太郎", "第一地区", "内部区分" }) Assert.DoesNotContain(text, page.Text);
        Assert.Contains("田中太郎", document.GetPage(2).Text);
    }

    [Fact]
    public void ScheduleIsOnePageAndIncludesEveryCalculatedDate()
    {
        string[] names = ["初七日", "二七日", "三七日", "四七日", "五七日", "六七日", "四十九日", "百ヶ日", "初盆"];
        var death = new DateOnly(2026, 2, 28);
        var days = names.Zip(new[] { 6, 13, 20, 27, 34, 41, 48, 99, 166 }, (label, offset) => (label, date: death.AddDays(offset))).ToArray();
        using var document = Render(new DaySchedulePdf("山田太郎", death, days));
        var page = Assert.Single(document.GetPages());
        Assert.True(page.Width < page.Height);
        Assert.Contains("忌日表", page.Text);
        Assert.Contains("山田太郎", page.Text);
        Assert.DoesNotContain("戒名・法名", page.Text);
        foreach (var (label, date) in days)
        {
            Assert.Contains(label, page.Text);
            Assert.Contains(date.ToString("yyyy年M月d日"), page.Text);
        }
    }

    [Fact]
    public void ScheduleKeepsLongNamesAndReadingsInSeparateColumns()
    {
        var report = new DaySchedulePdf("架空山田花子", new(2026, 2, 28), [("初七日", new(2026, 3, 6))],
            "清蓮院釋妙光大姉清蓮院釋妙光大姉清蓮院", "せいれんいんしゃくみょうこうだいし", "かくうやまだはなこ");
        using var document = Render(report);
        var page = Assert.Single(document.GetPages());
        Assert.Contains(report.DharmaName!, page.Text);
        Assert.Contains(report.DharmaReading!, page.Text);
        Assert.True(page.Letters.Single(letter => letter.Value == "花").BoundingBox.Right < page.Width / 2);
        Assert.All(page.Letters.Where(letter => letter.Value == "清"), letter => Assert.True(letter.BoundingBox.Left > page.Width / 2));
    }

    [Fact]
    public void InternalMapLabelsEveryPlotAndClearlyMarksTheRestrictedCopy()
    {
        var plots = Enumerable.Range(1, 300).Select(i => new NumberedPlot(new((i - 1) % 20 * 10, (i - 1) / 20 * 10, 9, 9), $"東-A-{i:D3}")).ToArray();
        plots[0] = new(new(0.85, 0.85, 8.3, 8.3), "東-A-001", 12,
            new([new(0.2, 0), new(1, 0), new(1, 0.5), new(0.5, 0.5), new(0.5, 1), new(0, 1)]));
        using var document = Render(new InternalMapPdf("東墓地", 2, true, 200, 150, plots,
            [new(FacilityKind.Entrance, new(54.5, 74.5))]));
        var page = Assert.Single(document.GetPages());
        Assert.Contains("寺務内部用", page.Text);
        Assert.Contains("下書き", page.Text);
        foreach (var plot in plots) Assert.Contains(plot.Code, page.Text);
        var contour = page.Paths.First(path => path.IsFilled && path.IsStroked);
        var start = page.Text.IndexOf(plots[0].Code, StringComparison.Ordinal);
        Assert.All(page.Letters.Skip(start).Take(plots[0].Code.Length), letter => Assert.True(contour.Contains(letter.BoundingBox)));
        Assert.EndsWith("入口", page.Text);
        foreach (var glyph in page.Letters.TakeLast(2).Select(letter => letter.BoundingBox))
            Assert.DoesNotContain(page.Letters.SkipLast(2), other => other.BoundingBox.Right > glyph.Left &&
                other.BoundingBox.Left < glyph.Right && other.BoundingBox.Bottom < glyph.Top && other.BoundingBox.Top > glyph.Bottom);
    }

    [Fact]
    public void DensePlotNumbersWrapWithinTheirOwnBounds()
    {
        var plots = Enumerable.Range(0, 1000).Select(i => new NumberedPlot(new(i % 40 * 10, i / 40 * 10, 9, 9), $"東-A-{i + 1:D4}")).ToArray();
        var bytes = new ReportPdfRenderer().Render(new InternalMapPdf("東墓地", 3, false, 400, 250, plots));
        using var document = PdfDocument.Open(bytes);
        var page = Assert.Single(document.GetPages());
        foreach (var plot in plots) Assert.Contains(plot.Code, page.Text);
    }

    [Fact]
    public void RejectsMissingGlyphsAndDoesNotLeakNamesInErrors()
    {
        var report = new DeathRegisterPdf(false, [Original with { SecularName = "架空名\U000E0100" }]);
        var error = Assert.Throws<UseCaseException>(() => new ReportPdfRenderer().Render(report));
        Assert.Equal("PDF_MISSING_GLYPH", error.Code);
        Assert.Contains("U+E0100", error.Message);
        Assert.DoesNotContain("架空名", error.Message);
    }

    private static PdfDocument Render(ReportPdf report, string? sample = null)
    {
        var bytes = new ReportPdfRenderer().Render(report);
        File.WriteAllBytes(Path.Combine(GuidePdfRendererTests.CreateArtifactDirectory(), (sample ?? report.TemplateId) + ".pdf"), bytes);
        var document = PdfDocument.Open(bytes);
        Assert.False(document.Advanced.TryGetEmbeddedFiles(out _));
        Assert.All(document.GetPages(), page =>
        {
            Assert.Empty(page.GetAnnotations());
            Assert.All(page.Letters, letter =>
            {
                Assert.InRange(letter.BoundingBox.Left, 0, page.Width);
                Assert.InRange(letter.BoundingBox.Right, 0, page.Width);
                Assert.InRange(letter.BoundingBox.Top, 0, page.Height);
                Assert.InRange(letter.BoundingBox.Bottom, 0, page.Height);
            });
        });
        return document;
    }
}
