using Danka.NET.Application.Tables;
using Danka.NET.Domain.Tables;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Danka.NET.Infrastructure.Pdf;

public sealed partial class ReportPdfRenderer
{
    private static bool HasHeading(TableLayoutSpec layout, TableGroup group) =>
        layout.ShowGroupHeader && group.Title.Length > 0 && (!layout.SkipEmptyGroups || group.Rows.Count > 0);

    private static IEnumerable<(TableGroup Group, TableRow? Row)> TableEntries(TablePdf table)
    {
        foreach (var group in table.Groups)
        {
            if (HasHeading(table.Definition.Layout, group)) yield return (group, null);
            foreach (var row in group.Rows) yield return (group, row);
        }
    }

    private static void ExportTable(PdfDocument document, TablePdf table, CancellationToken token)
    {
        const double margin = 18;
        var layout = table.Definition.Layout;
        var paper = table.Definition.Page;
        var vertical = layout.WritingDirection == WritingDirection.Vertical;
        var bands = layout.LayoutStyle == TableLayoutStyle.TwoBandVerticalColumns;
        var repeat = paper.PaginationMode == PaginationMode.RepeatHeaderPerPage;
        var painter = new VerticalTextPainter(paper.FontFamilyName, paper.FallbackFontStyle, table.Warnings);
        using var entries = TableEntries(table).GetEnumerator();
        var more = entries.MoveNext();
        while (more)
        {
            token.ThrowIfCancellationRequested();
            var page = Page(document, table);
            using var graphics = XGraphics.FromPdfPage(page);
            var width = page.Width.Point - 2 * margin;
            var height = page.Height.Point - 2 * margin;
            var capacity = vertical ? paper.ColumnsPerPage : (int)(height / 45);
            if (capacity < 4) throw new InvalidDataException("Invalid column count.");
            var step = (vertical ? width : height) / capacity;
            var index = 0;
            if (document.PageCount == 1 || repeat)
            {
                if (layout.ShowTitleColumnOrHeader) DrawTitle(Next());
                if (!bands) DrawGrid(Next(), table.Headers, true);
                if (repeat && entries.Current.Row != null && HasHeading(layout, entries.Current.Group))
                    DrawGroup(Next(), entries.Current.Group);
            }
            while (more && index < capacity)
            {
                token.ThrowIfCancellationRequested();
                var (group, row) = entries.Current;
                if (repeat && row is null && group.Rows.Count > 0 && index == capacity - 1) break;
                var bounds = Next();
                if (row is null) DrawGroup(bounds, group);
                else if (bands) DrawBands(graphics, painter, layout, paper, bounds, row);
                else DrawGrid(bounds, row.Cells, false);
                more = entries.MoveNext();
            }
            if (!repeat && paper.ShowPasteGuide && (more || document.PageCount > 1))
            {
                if (more) PasteGuide(vertical ? margin : margin + height);
                if (document.PageCount > 1) PasteGuide(vertical ? margin + width : margin);
            }

            XRect Next()
            {
                var bounds = vertical ? new XRect(margin + width - step * (index + 1), margin, step, height)
                    : new XRect(margin, margin + index * step, width, step);
                if (index > 0 || !repeat && document.PageCount > 1)
                    Separator(graphics, vertical ? bounds.Right : bounds.Left, bounds.Top, vertical ? height : width, vertical, paper.BorderStyle);
                index++;
                return bounds;
            }

            void PasteGuide(double edge)
            {
                var guide = new XPen(XColors.LightGray, 0.4);
                if (vertical)
                {
                    graphics.DrawLine(guide, edge, 5, edge, margin);
                    graphics.DrawLine(guide, edge, margin + height, edge, margin + height + 13);
                }
                else
                {
                    graphics.DrawLine(guide, 5, edge, margin, edge);
                    graphics.DrawLine(guide, margin + width, edge, margin + width + 13, edge);
                }
            }

            void DrawTitle(XRect bounds)
            {
                if (!vertical)
                {
                    painter.DrawHorizontal(graphics, table.Title, bounds, 23, XBrushes.Black, paper.BoldHeadings, true);
                    return;
                }
                var title = table.Title.Split('　', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var size = Math.Min(step * 0.75, height * 0.10);
                if (title.Length == 2)
                {
                    painter.Draw(graphics, title[0], new(bounds.X, margin + 8, step, height * 0.42), size * 0.83, XBrushes.Black, paper.BoldHeadings);
                    bounds = new(bounds.X, margin + height * 0.46, step, height * 0.53);
                }
                painter.Draw(graphics, title.LastOrDefault() ?? "", bounds, size, XBrushes.Black, paper.BoldHeadings);
            }

            void DrawGroup(XRect bounds, TableGroup group)
            {
                if (bands)
                {
                    var (top, bottom) = SplitBands(graphics, bounds, layout.UpperBandRatio, paper.BorderStyle);
                    painter.Draw(graphics, group.Title, top, Math.Min(step * 0.74, height * 0.091), XBrushes.Black, paper.BoldHeadings);
                    painter.Draw(graphics, group.Subtitle, bottom, Math.Min(step * 0.60, height * 0.067), XBrushes.Black, paper.BoldHeadings);
                    return;
                }
                var text = string.Join('　', group.Title, group.Subtitle).Trim();
                if (vertical) painter.Draw(graphics, text, bounds, Math.Min(step * 0.6, 30), XBrushes.Black, paper.BoldHeadings, true);
                else painter.DrawHorizontal(graphics, text, bounds, 16, XBrushes.Black, paper.BoldHeadings, true);
            }

            void DrawGrid(XRect bounds, IReadOnlyList<string> cells, bool header)
            {
                var unit = (vertical ? height : width) / layout.Slots.Sum(slot => slot.WidthWeight);
                var start = margin;
                for (var i = 0; i < cells.Count; i++)
                {
                    var slot = layout.Slots[i];
                    var length = unit * slot.WidthWeight;
                    var cell = vertical ? new XRect(bounds.X, start, step, length) : new XRect(start, bounds.Y, length, step);
                    if (length <= 8) throw TooLong();
                    if (i > 0) Separator(graphics, cell.Left, cell.Top, step, !vertical, paper.BorderStyle);
                    var bold = header ? paper.BoldHeadings : slot.Bold;
                    var size = header ? 1 : Scale(slot.FontScale);
                    if (vertical)
                        painter.Draw(graphics, cells[i], new(cell.X + 2, cell.Y + 3, cell.Width - 4, cell.Height - 6),
                            Math.Min(step * 0.61, 19 * size), XBrushes.Black, bold, true);
                    else
                        painter.DrawHorizontal(graphics, cells[i], new(cell.X + 4, cell.Y + 2, cell.Width - 8, cell.Height - 4),
                            12 * size, XBrushes.Black, bold, header);
                    start += length;
                }
            }
        }
    }

    private static double Scale(FontScale scale) => scale switch { FontScale.Large => 1.25, FontScale.Small => 0.78, _ => 1 };

    private static void DrawBands(XGraphics graphics, VerticalTextPainter painter, TableLayoutSpec layout, TablePageSpec paper,
        XRect bounds, TableRow row)
    {
        var (top, bottom) = SplitBands(graphics, bounds, layout.UpperBandRatio, paper.BorderStyle);
        var split = layout.Slots.Length == 3;
        for (var i = 0; i < layout.Slots.Length; i++)
        {
            var slot = layout.Slots[i];
            var upper = slot.Placement == TablePlacement.UpperBand;
            var cell = upper ? top : bottom;
            if (!upper && split)
            {
                var right = slot.Placement == TablePlacement.LowerBandRight;
                cell = new(bottom.X + (right ? bottom.Width * 0.56 : 0), bottom.Y, bottom.Width * (right ? 0.44 : 0.56), bottom.Height);
            }
            var size = Math.Min(cell.Width * 0.82, bounds.Height * (upper ? 0.064 : 0.050) * Scale(slot.FontScale));
            painter.Draw(graphics, row.Cells[i], cell, size, XBrushes.Black, slot.Bold);
        }
    }

    private static (XRect Top, XRect Bottom) SplitBands(XGraphics graphics, XRect bounds, double ratio, BorderStyle style)
    {
        var line = bounds.Y + bounds.Height * ratio;
        if (style != BorderStyle.Minimal)
            graphics.DrawLine(new XPen(XColors.Gray, 0.4), bounds.Left, line, bounds.Right, line);
        return (new(bounds.X + 3, bounds.Y + 7, bounds.Width - 6, line - bounds.Y - 12),
            new(bounds.X + 3, line + 6, bounds.Width - 6, bounds.Bottom - line - 9));
    }

    private static void Separator(XGraphics graphics, double x, double y, double length, bool vertical, BorderStyle style)
    {
        if (style == BorderStyle.Minimal) return;
        if (vertical)
        {
            graphics.DrawLine(new XPen(XColors.DimGray, 0.8), x, y, x, y + length);
            if (style == BorderStyle.DoubleRule)
                graphics.DrawLine(new XPen(XColors.DimGray, 0.4), x - 2.2, y, x - 2.2, y + length);
        }
        else graphics.DrawLine(new XPen(XColors.Gray, 0.4), x, y, x + length, y);
    }
}
