using Danka.NET.Application.Export;
using Danka.NET.Application.Genealogy;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using static Danka.NET.Domain.Genealogy.FamilyTreeLayout;
using static Danka.NET.Infrastructure.Pdf.GuidePdfFontResolver;

namespace Danka.NET.Infrastructure.Pdf;

public sealed partial class ReportPdfRenderer
{
    private static void FamilyTree(PdfDocument document, FamilyTreePdf tree, CancellationToken token)
    {
        var first = Page(document, tree);
        var frame = new XRect(Margin, 86, first.Width.Point - 2 * Margin, first.Height.Point - 124);
        var width = tree.Cards.Max(card => card.X) + CardWidth;
        var height = tree.Cards.Max(card => card.Y) + CardHeight;
        foreach (var segment in tree.Segments)
        {
            width = Math.Max(width, Math.Max(segment.X1, segment.X2));
            height = Math.Max(height, Math.Max(segment.Y1, segment.Y2));
        }
        var scale = Math.Clamp(Math.Min(frame.Width / width, frame.Height / height), 0.73, 1.15);
        var columns = Starts(tree.Cards.Select(card => card.X), frame.Width / scale - CardWidth, 0);
        var rows = Starts(tree.Cards.Select(card => card.Y), frame.Height / scale - CardHeight, 36);
        var tiles = tree.Cards.GroupBy(card => (Row: rows.FindLastIndex(y => y <= card.Y), Column: columns.FindLastIndex(x => x <= card.X)))
            .OrderBy(g => g.Key.Row).ThenBy(g => g.Key.Column).ToArray();
        var numbers = tiles.Select((tile, i) => (tile.Key, Page: i + 1)).ToDictionary(t => t.Key, t => t.Page);
        var line = new XPen(Ink.Color, 1.25);
        var former = new XPen(Ink.Color, 1.25) { DashStyle = XDashStyle.Dash };
        List<string> details = [];
        for (var i = 0; i < tiles.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var tile = tiles[i];
            var (row, column) = tile.Key;
            using var graphics = XGraphics.FromPdfPage(i == 0 ? first : Page(document, tree));
            Header(graphics);
            if (tiles.Length > 1)
            {
                var position = $"上から {row + 1} 段目　左から {column + 1} 枚目";
                if (numbers.TryGetValue((row, column - 1), out var left)) position += $"　　左は {left} 頁";
                if (numbers.TryGetValue((row, column + 1), out var right)) position += $"　　右は {right} 頁";
                if (numbers.TryGetValue((row - 1, column), out var above)) position += $"　　上は {above} 頁";
                if (numbers.TryGetValue((row + 1, column), out var below)) position += $"　　下は {below} 頁";
                Text(graphics, position, new(Margin, frame.Bottom + 6, frame.Width, 20), 10, true);
            }
            var x = Math.Max(0, frame.Width - width * scale) / 2;
            var y = Math.Max(0, frame.Height - height * scale) / 2;
            var bleed = columns.Count > 1 ? 12 * scale : 1;
            graphics.IntersectClip(new XRect(frame.X - bleed, frame.Y - 1, frame.Width + bleed * 2, frame.Height + 2));
            graphics.TranslateTransform(frame.X + x - columns[column] * scale, frame.Y + y - rows[row] * scale);
            graphics.ScaleTransform(scale);
            foreach (var s in tree.Segments)
                graphics.DrawLine(s.Dashed ? former : line, s.X1, s.Y1, s.X2, s.Y2);
            foreach (var label in tree.Labels)
                if (tile.Any(c => c.X < label.X && label.X < c.X + CardWidth && label.Y < c.Y && label.Y >= c.Y - 24))
                    Text(graphics, label.Text, new(label.X - 17, label.Y - 9, 34, 18), 13, true);
            if (tree.UnlinkedHeadingY is { } heading && tile.Any(c => c.Y > heading))
            {
                var top = tile.Where(c => c.Y > heading).Min(c => c.Y) - 36;
                Text(graphics, FamilyCardText.Unlinked, new(columns[column], top, Math.Max(310, width), 30), 15);
            }
            foreach (var card in tile)
            {
                token.ThrowIfCancellationRequested();
                DrawFamilyCard(graphics, card, details);
            }
        }

        if (tree.Office is { Notes.Count: > 0 } copy)
        {
            details.Add("寺務用の備考");
            details.AddRange(copy.Notes);
        }
        if (details.Count == 0) return;
        var font = Font(12);
        var canvas = NextSheet();
        var cursor = frame.Top;
        try
        {
            foreach (var text in details)
            {
                token.ThrowIfCancellationRequested();
                foreach (var row in Wrap(canvas, text, font, frame.Width - 12))
                {
                    if (cursor + 19 > frame.Bottom)
                    {
                        canvas.Dispose();
                        canvas = NextSheet();
                        cursor = frame.Top;
                    }
                    if (row.Length > 0) canvas.DrawString(row, font, Ink, new XPoint(Margin + 6, cursor + 14));
                    cursor += 19;
                }
                cursor += 10;
            }
        }
        finally { canvas.Dispose(); }

        XGraphics NextSheet()
        {
            var graphics = XGraphics.FromPdfPage(Page(document, tree));
            Header(graphics);
            return graphics;
        }

        void Header(XGraphics graphics)
        {
            var office = tree.Office;
            var title = Shorten(tree.HouseholdName, "世帯名", 364);
            Text(graphics, $"{title}　家系図", new(Margin, 15, 450, 32), 22);
            var label = office is null ? "檀家お渡し用" : "寺務控え";
            if (office?.HouseholdCode is { Length: > 0 } code) label += $"　世帯番号 {Shorten(code, "世帯番号", 180)}";
            Text(graphics, $"{label}　　左　氏名（俗名）　　右　戒名・法名", new(Margin, 49, 480, 18), 11);
            graphics.DrawString(Shorten(tree.TempleName, "寺院名", 275), Font(13), Ink,
                new XRect(frame.Right - 280, 17, 280, 28), XStringFormats.CenterRight);
            graphics.DrawString(FormattableString.Invariant($"発行日　{tree.IssuedOn:yyyy年M月d日}　　{document.PageCount} 頁"),
                Font(11), Ink, new XRect(frame.Right - 280, 49, 280, 18), XStringFormats.CenterRight);
            graphics.DrawLine(Rule, Margin, 73, frame.Right, 73);

            string Shorten(string text, string field, double available)
            {
                var lines = Wrap(graphics, text, Font(13), available - 16);
                if (lines.Length == 1) return text;
                if (document.PageCount == 1) details.Add($"{field}　{text}");
                return lines[0] + "…";
            }
        }

        static List<double> Starts(IEnumerable<double> positions, double distance, double before)
        {
            List<double> starts = [0];
            foreach (var value in positions.Order())
                if (value - starts[^1] > distance + 0.001) starts.Add(value - before);
            return starts;
        }
    }

    private static void DrawFamilyCard(XGraphics graphics, FamilyPrintCard card, List<string> details)
    {
        var x = card.X;
        var y = card.Y;
        var paired = !string.IsNullOrWhiteSpace(card.DharmaName);
        var column = paired ? CardWidth / 2 : CardWidth;
        graphics.DrawRectangle(XBrushes.White, x, y, CardWidth, CardHeight);
        graphics.DrawRectangle(Tint, x, y, CardWidth, 20);
        graphics.DrawRectangle(new XPen(Ink.Color, 0.85), x, y, CardWidth, CardHeight);
        if (paired) graphics.DrawLine(Rule, x + column, y + 24, x + column, y + 72);
        var overflow = false;
        var leftReading = Reading(card.Reading);
        var rightReading = Reading(card.DharmaReading);
        var readingRows = Math.Max(leftReading.Length, rightReading.Length);
        Name(card.Name, leftReading, x);
        if (paired) Name(card.DharmaName!, rightReading, x + column);
        var date = Lines(card.Dates, CardWidth - 12, 1);
        Text(graphics, date[0], new(x + 5, y + 75, CardWidth - 10, 19), 13, true, 11);
        var caption = Lines(card.Caption, CardWidth - 64, 1);
        Text(graphics, caption[0], new(x + 6, y + 1, CardWidth - 60, 18), 13, false, 11);
        if (!overflow) return;
        var marker = $"別紙{details.Count + 1}";
        Text(graphics, marker, new(x + CardWidth - 52, y + 1, 48, 18), 12, true);
        details.Add($"{marker}　{card.Caption}\n氏名（俗名）　{card.Name}　{card.Reading}\n戒名・法名　{card.DharmaName}　{card.DharmaReading}\n{card.Dates}".TrimEnd());

        string[] Reading(string? text) => string.IsNullOrWhiteSpace(text) ? [] : Lines(text, column - 12, 2);

        void Name(string value, string[] readings, double left)
        {
            var names = Lines(value, column - 12, readingRows == 0 ? 3 : 2);
            var height = (54 - readingRows * 13) / names.Length;
            for (var i = 0; i < names.Length; i++)
                Text(graphics, names[i], new(left + 5, y + 21 + i * height, column - 10, height), Math.Min(17, height - 1), true, 11);
            for (var i = 0; i < readings.Length; i++)
                Text(graphics, readings[i], new(left + 5, y + 75 - (readingRows - i) * 13, column - 10, 13), 12, true, 11);
        }

        string[] Lines(string text, double available, int limit)
        {
            var lines = Wrap(graphics, text, Font(12), available);
            if (lines.Length <= limit) return lines;
            overflow = true;
            var first = Wrap(graphics, text, Font(12), available - 14)[0];
            return [first + "…"];
        }
    }
}
