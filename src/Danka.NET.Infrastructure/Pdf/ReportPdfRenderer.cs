using System.Globalization;
using System.Text;
using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Tables;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Maps;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Tables;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using static Danka.NET.Infrastructure.Pdf.GuidePdfFontResolver;

namespace Danka.NET.Infrastructure.Pdf;

public sealed partial class ReportPdfRenderer : IReportPdfRenderer
{
    private static readonly XSolidBrush Ink = new(XColor.FromArgb(32, 53, 68));
    private static readonly XBrush Tint = new XSolidBrush(XColor.FromArgb(240, 244, 246));
    private static readonly XPen Rule = new(XColor.FromArgb(188, 201, 208), 0.5);
    private const double Margin = 36;

    public byte[] Render(ReportPdf report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        cancellationToken.ThrowIfCancellationRequested();
        if (report.RowCount == 0 && (report is not TablePdf empty || !empty.Groups.Any(group => HasHeading(empty.Definition.Layout, group))))
            throw new UseCaseException("REPORT_EMPTY", "出力する記録がありません。");
        EnsureInstalled();
        using var document = new PdfDocument();
        document.Info.Creator = "Danka.NET";
        switch (report)
        {
            case TablePdf table:
                document.Info.Title = "表作成";
                ExportTable(document, table, cancellationToken);
                break;
            case FamilyTreePdf family:
                document.Info.Title = "家系図";
                FamilyTree(document, family, cancellationToken);
                break;
            case DeathRegisterPdf register:
                document.Info.Title = "過去帳";
                if (register.Vertical) VerticalRegister(document, register, cancellationToken);
                else Table(document, register, "寺務内部用", ["没年月日・原記載", "俗名", "戒名・法名", "年齢・原記載"],
                    [200, 202, 224, 144], register.Entries.Select(entry => RegisterFields(entry, vertical: false)), cancellationToken);
                break;
            case MemorialListPdf list:
                document.Info.Title = MemorialText.ListTitle;
                Table(document, list, $"寺務内部用　{list.TargetYear}年　年忌の設定 第{list.RuleVersion}版",
                    [MemorialText.DueDateHeader, "年忌", "俗名", "戒名・法名", "関連世帯", "要確認事項"], [88, 110, 126, 142, 150, 154],
                    list.Lines.Select(line => new[] { line.Due?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) ?? "未定", line.Label, line.SecularName,
                        line.DharmaName ?? "", line.Households, line.Review }), cancellationToken);
                break;
            case AddressLabelsPdf labels:
                document.Info.Title = "宛名";
                Addresses(document, labels, cancellationToken);
                break;
            case InternalMapPdf map:
                document.Info.Title = "寺務内部用　区画図";
                Map(document, map, cancellationToken);
                break;
            case DaySchedulePdf schedule:
                document.Info.Title = "忌日表";
                Schedule(document, schedule, cancellationToken);
                break;
            default: throw new ArgumentException("Unknown report.", nameof(report));
        }
        cancellationToken.ThrowIfCancellationRequested();
        using var output = new MemoryStream();
        try
        {
            document.Save(output, false);
            cancellationToken.ThrowIfCancellationRequested();
            return output.ToArray();
        }
        finally { Array.Clear(output.GetBuffer()); }
    }

    private static PdfPage Page(PdfDocument document, ReportPdf report)
    {
        var page = document.AddPage();
        switch (GuideTemplateSettings.Profiles[report.TemplateId])
        {
            case "dynamic" when report is TablePdf table:
                var settings = table.Definition.Page;
                var (shortEdge, longEdge) = settings.PaperSize switch
                {
                    TablePaperSize.A4 => (210, 297),
                    TablePaperSize.B4 => (257, 364),
                    TablePaperSize.A3 => (297, 420),
                    TablePaperSize.B5 => (182, 257),
                    _ => throw new InvalidDataException("Unknown paper size.")
                };
                var landscape = settings.Orientation == TableOrientation.Landscape;
                page.Width = XUnit.FromMillimeter(landscape ? longEdge : shortEdge);
                page.Height = XUnit.FromMillimeter(landscape ? shortEdge : longEdge);
                break;
            case "postcard-portrait":
                page.Width = XUnit.FromMillimeter(100);
                page.Height = XUnit.FromMillimeter(148);
                break;
            case "A4-landscape":
                page.Size = PageSize.A4;
                page.Orientation = PageOrientation.Landscape;
                break;
            case "A4-portrait":
                page.Size = PageSize.A4;
                break;
            default: throw new InvalidDataException("Unknown report profile.");
        }
        return page;
    }

    private static void Heading(XGraphics graphics, PdfDocument document, string description, double width)
    {
        graphics.DrawString(document.Info.Title, Font(22), Ink, new XPoint(Margin, 42));
        graphics.DrawString($"{document.PageCount} 頁", Font(10), Ink, new XRect(Margin, 23, width, 20), XStringFormats.CenterRight);
        Text(graphics, description, new XRect(Margin, 50, width, 18), 11);
    }

    private static string[] RegisterFields(RegisterEntry entry, bool vertical)
    {
        var date = entry.DeathDate;
        var text = string.IsNullOrWhiteSpace(date.RawText) ? date.Precision switch
        {
            DatePrecision.FullDate => $"{date.GregorianYear}年{date.Month}月{date.Day}日",
            DatePrecision.YearMonth => $"{date.GregorianYear}年{date.Month}月",
            DatePrecision.Year => $"{date.GregorianYear}年",
            _ => "不詳"
        } : date.RawText;
        var age = $"{entry.AgeLabel}{entry.Age}";
        return vertical ? [text, entry.DharmaName ?? "", entry.SecularName, age] : [text, entry.SecularName, entry.DharmaName ?? "", age];
    }

    private static void Table(PdfDocument document, ReportPdf report, string description, string[] headers, double[] widths,
        IEnumerable<string[]> rows, CancellationToken token)
    {
        var font = Font(11);
        var graphics = NextPage();
        var top = 106d;
        const double lineHeight = 16;
        try
        {
            var index = 0;
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                var cells = row.Select((value, i) => Wrap(graphics, value, font, widths[i] - 12)).ToArray();
                var lines = cells.Max(cell => cell.Length);
                var height = lineHeight * lines + 10;
                if (height > 453) throw TooLong();
                if (top + height > 559)
                {
                    graphics.Dispose();
                    graphics = NextPage();
                    top = 106;
                }
                var x = Margin;
                if (index++ % 2 != 0) graphics.DrawRectangle(Tint, x, top, widths.Sum(), height);
                for (var i = 0; i < cells.Length; i++)
                {
                    for (var j = 0; j < cells[i].Length; j++)
                        graphics.DrawString(cells[i][j], font, Ink, new XPoint(x + 6, top + 17 + j * lineHeight));
                    x += widths[i];
                }
                top += height;
                graphics.DrawLine(Rule, Margin, top, x, top);
            }
        }
        finally { graphics.Dispose(); }

        XGraphics NextPage()
        {
            var page = Page(document, report);
            var canvas = XGraphics.FromPdfPage(page);
            Heading(canvas, document, description, widths.Sum());
            canvas.DrawRectangle(Ink, Margin, 78, widths.Sum(), 28);
            var x = Margin;
            for (var i = 0; i < headers.Length; i++)
            {
                canvas.DrawString(headers[i], font, XBrushes.White, new XPoint(x + 6, 96));
                x += widths[i];
            }
            return canvas;
        }
    }

    private static void VerticalRegister(PdfDocument document, DeathRegisterPdf register, CancellationToken token)
    {
        string[] headers = ["没年月日", "戒名・法名", "俗名", "年齢"];
        var painter = new VerticalTextPainter(null, FallbackFontStyle.Mincho, []);
        foreach (var entries in register.Entries.Chunk(5))
        {
            token.ThrowIfCancellationRequested();
            var page = Page(document, register);
            using var graphics = XGraphics.FromPdfPage(page);
            var width = page.Width.Point - 2 * Margin;
            Heading(graphics, document, "寺務内部用", width);
            var x = Margin + width;
            for (var i = 0; i < entries.Length; i++)
            {
                var fields = RegisterFields(entries[i], vertical: true);
                var left = x - width / 5;
                graphics.DrawRectangle(Tint, left, 78, width / 5, 74);
                graphics.DrawRectangle(Rule, left, 78, width / 5, 722);
                for (var j = 0; j < fields.Length; j++)
                {
                    var cellLeft = x - width / 20 * (j + 1);
                    painter.Draw(graphics, headers[j], new(cellLeft, 84, width / 20, 62), 12, Ink);
                    painter.Draw(graphics, fields[j], new(cellLeft, 162, width / 20, 628), 16, Ink);
                }
                x = left;
            }
        }
    }

    private static void Addresses(PdfDocument document, AddressLabelsPdf labels, CancellationToken token)
    {
        foreach (var address in labels.Addresses)
        {
            token.ThrowIfCancellationRequested();
            if (!address.CanMail) throw new UseCaseException("MAILING_ADDRESS_INCOMPLETE", "宛名と住所を確認してください。");
            var page = Page(document, labels);
            using var graphics = XGraphics.FromPdfPage(page);
            var width = page.Width.Point - 56;
            Text(graphics, $"〒 {address.PostalCode}", new XRect(28, 38, width, 24), 15);
            var font = Font(13);
            var lines = Wrap(graphics, address.Address!, font, width);
            if (lines.Length > 6) throw TooLong();
            for (var i = 0; i < lines.Length; i++) graphics.DrawString(lines[i], font, XBrushes.Black, new XPoint(28, 103 + 21 * i));
            Text(graphics, $"{address.RepresentativeName}　様", new XRect(28, 231, width, 40), 20, true);
        }
    }

    private static void Schedule(PdfDocument document, DaySchedulePdf schedule, CancellationToken token)
    {
        if (schedule.Days.Count > 12) throw TooLong();
        var page = Page(document, schedule);
        using var graphics = XGraphics.FromPdfPage(page);
        var width = page.Width.Point - 2 * Margin;
        graphics.DrawString("忌日表", Font(26), Ink, new XRect(Margin, 30, width, 40), XStringFormats.Center);
        var paired = !string.IsNullOrWhiteSpace(schedule.DharmaName);
        var boxWidth = paired ? (width - 12) / 2 : width;
        NameBox(Margin, "俗名", $"{schedule.SecularName}　様", schedule.SecularReading);
        if (paired) NameBox(Margin + boxWidth + 12, "戒名・法名", schedule.DharmaName!, schedule.DharmaReading);
        Text(graphics, FormattableString.Invariant($"命日　{schedule.DeathDate:yyyy年M月d日}"), new XRect(Margin, 192, width, 25), 14, true);
        var rowHeight = Math.Min(57, 548d / schedule.Days.Count);
        for (var i = 0; i < schedule.Days.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var (name, date) = schedule.Days[i];
            var top = 232 + i * rowHeight;
            if (i % 2 == 0) graphics.DrawRectangle(Tint, Margin, top, width, rowHeight);
            Text(graphics, name, new XRect(Margin + 24, top, 173, rowHeight), 16);
            Text(graphics, date.ToString("yyyy年M月d日", CultureInfo.InvariantCulture), new XRect(Margin + 220, top, width - 224, rowHeight), 16);
            graphics.DrawLine(Rule, Margin, top + rowHeight, Margin + width, top + rowHeight);
        }

        void NameBox(double x, string label, string name, string? reading)
        {
            graphics.DrawRectangle(Tint, x, 76, boxWidth, 108);
            Text(graphics, label, new XRect(x, 82, boxWidth, 18), 11, true);
            Lines(name, 102, 44, 18, 14);
            if (!string.IsNullOrWhiteSpace(reading)) Lines(reading, 148, 30, 11, 10);

            void Lines(string value, double top, double height, int size, int minimum)
            {
                var lines = Wrap(graphics, value, Font(minimum), boxWidth - 20);
                if (lines.Length > 2) throw TooLong();
                var step = height / lines.Length;
                for (var j = 0; j < lines.Length; j++)
                    Text(graphics, lines[j], new XRect(x + 8, top + j * step, boxWidth - 16, step), size, true, minimum);
            }
        }
    }

    private static void Map(PdfDocument document, InternalMapPdf map, CancellationToken token)
    {
        var page = Page(document, map);
        using var graphics = XGraphics.FromPdfPage(page);
        var width = page.Width.Point - 2 * Margin;
        var height = page.Height.Point - 120;
        var area = map.Area ?? new MapRectangle(0, 0, map.Width, map.Height);
        if (area.Validate(map.Width, map.Height).Count != 0) throw new UseCaseException("MAP_AREA_INVALID", "図面の範囲を確認してください。");
        var label = map.Area.HasValue ? "　エリア拡大図" : "";
        Heading(graphics, document, $"{map.Name}　第{map.Version}版（{(map.Draft ? "下書き" : "公開済み")}）{label}", width);
        var layout = new PdfMap(new(Margin, 84, width, height), area);
        graphics.IntersectClip(layout.Clip);
        if (map.Background is { } image) layout.Background(page, graphics, image.Png, image.Scale, image.Offset, token);
        var pen = new XPen(Ink.Color, 0.6);
        var fill = new XSolidBrush(XColor.FromArgb(200, XColors.White));
        foreach (var plot in map.Plots)
        {
            token.ThrowIfCancellationRequested();
            var bounds = plot.Bounds;
            if (!bounds.Fits(map.Width, map.Height, plot.RotationDegrees, plot.Polygon))
                throw new UseCaseException("MAP_SHAPE_INVALID", "図形の位置を確認してください。");
            layout.Plot(graphics, bounds, plot.RotationDegrees, plot.Polygon, pen, fill);
            if (string.IsNullOrWhiteSpace(plot.Code)) continue;
            var frame = layout.Rectangle(bounds.LabelBounds(plot.RotationDegrees, plot.Polygon));
            if (plot.IsStructure) frame = new(frame.X, frame.Y, frame.Width, Math.Min(18, frame.Height));
            var printedHeight = DrawPlotCode(graphics, plot.Code, frame);
            if (map.Markers is { Count: > 0 })
                layout.Reserve(new XRect(frame.X, frame.Y + (frame.Height - printedHeight) / 2, frame.Width, printedHeight));
        }
        var markerFont = Font(10);
        foreach (var marker in map.Markers ?? [])
            layout.Facility(graphics, markerFont, marker.Kind, marker.Position, marker.LabelRaw);
    }

    private static double DrawPlotCode(XGraphics graphics, string code, XRect bounds)
    {
        var font = Font(5);
        if (bounds.Width < 7 || bounds.Height < 7) throw TooLong();
        var lines = Wrap(graphics, code, font, bounds.Width - 1);
        if (lines.Length == 1)
            return 1.2 * Text(graphics, code, bounds, Math.Min(12, bounds.Height * 0.8), true, 5, padding: 1);
        if (lines.Length * 6 > bounds.Height) throw TooLong();
        var top = bounds.Y + (bounds.Height - lines.Length * 6) / 2;
        foreach (var line in lines)
        {
            graphics.DrawString(line, font, Ink, new XRect(bounds.X, top, bounds.Width, 6), XStringFormats.Center);
            top += 6;
        }
        return lines.Length * 6;
    }

    private static string[] Wrap(XGraphics graphics, string value, XFont font, double width)
    {
        var lines = new List<string>();
        var text = new StringBuilder();
        var used = 0d;
        foreach (var rune in Printable(value).EnumerateRunes())
        {
            var glyph = rune.ToString();
            var advance = glyph == "\n" ? 0 : graphics.MeasureString(glyph, font).Width;
            if (glyph == "\n" || used + advance > width)
            {
                lines.Add(text.ToString());
                text.Clear();
                used = 0;
            }
            if (glyph != "\n") text.Append(glyph);
            used += advance;
        }
        lines.Add(text.ToString());
        return lines.ToArray();
    }

    private static double Text(XGraphics graphics, string value, XRect frame, double size, bool center = false, double minimum = 9, double padding = 2)
    {
        var text = Printable(value).Replace('\n', '　');
        var font = Font(size);
        var width = graphics.MeasureString(text, font).Width;
        if (width > frame.Width - padding) size *= (frame.Width - padding) / width;
        if (size < minimum) throw TooLong();
        graphics.DrawString(text, Font(size), Ink, frame, center ? XStringFormats.Center : XStringFormats.CenterLeft);
        return size;
    }

    private static string Printable(string value)
    {
        var text = value.ReplaceLineEndings("\n").Replace('\t', '　');
        var font = Font(11);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\n') continue;
            if (rune == Rune.ReplacementChar || GlyphHelper.GlyphIndexFromCodePoint(rune.Value, font) == 0)
                throw new UseCaseException("PDF_MISSING_GLYPH", $"印字できない文字（U+{rune.Value:X4}）があります。原記載を確認してください。PDFは保存していません。");
        }
        return text;
    }

    private static UseCaseException TooLong() => new("PDF_TEXT_OVERFLOW", "帳票に収まらない文字列があります。出力対象を確認してください。PDFは保存していません。");
}
