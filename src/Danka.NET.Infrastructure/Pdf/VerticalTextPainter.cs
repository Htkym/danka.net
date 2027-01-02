using System.Text;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Tables;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using static System.Buffers.Binary.BinaryPrimitives;
using static Danka.NET.Infrastructure.Pdf.SystemFontCatalog;

namespace Danka.NET.Infrastructure.Pdf;

internal sealed class VerticalTextPainter
{
    private readonly List<string> warnings;
    private readonly Face[] candidates;
    private readonly Dictionary<(string Key, double Size, bool Bold), XFont> fonts = [];
    private readonly Dictionary<(int Value, int Selector), Glyph> resolved = [];
    private int fallbackCount;
    private string? firstSubstitution;
    private int warningIndex;

    internal VerticalTextPainter(string? family, FallbackFontStyle style, List<string> warnings)
    {
        GuidePdfFontResolver.EnsureInstalled();
        this.warnings = warnings;
        candidates = Candidates(family, style).Distinct().SkipWhile(face => face.Font.Value is null).ToArray();
        var actual = candidates.FirstOrDefault()?.Family;
        if (!string.IsNullOrWhiteSpace(family) && !string.Equals(family, actual, StringComparison.OrdinalIgnoreCase))
            warnings.Add($"このパソコンでは「{family}」を使えないため、「{actual ?? "Droid Sans Fallback"}」で表示しています。");
    }

    internal void Draw(XGraphics graphics, string text, XRect bounds, double size, XBrush brush, bool bold = false, bool center = false)
    {
        var glyphs = Resolve(text);
        if (glyphs.Count == 0) return;
        for (int columns = 1; columns <= Math.Min(3, glyphs.Count); columns++)
        {
            int rows = (glyphs.Count + columns - 1) / columns;
            double fontSize = Math.Min(size, Math.Min(bounds.Width / columns, bounds.Height / rows / 1.1));
            if (fontSize < size * 0.65) continue;
            double step = Math.Min(bounds.Height / rows, fontSize * 1.2);
            double pitch = Math.Min(bounds.Width / columns, fontSize * 1.2);
            double right = bounds.X + (bounds.Width + (columns - 1) * pitch) / 2;
            double top = bounds.Y + (center ? (bounds.Height - step * rows) / 2 : 0);
            for (int i = 0; i < glyphs.Count; i++)
            {
                var glyph = glyphs[i];
                double x = right - i / rows * pitch;
                double y = top + (i % rows + 0.5) * step;
                double shift = glyph.Text is "、" or "。" ? 0.55
                    : "ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮヵヶ".Contains(glyph.Text, StringComparison.Ordinal) ? 0.13 : 0;
                var box = new XRect(x + shift * fontSize - pitch / 2, y - shift * fontSize - step / 2, pitch, step);
                if ("ー‐－―〜…（）「」『』【】〔〕〈〉《》［］()[]{}-".Contains(glyph.Text, StringComparison.Ordinal))
                {
                    var state = graphics.Save();
                    graphics.RotateAtTransform(90, new XPoint(x, y));
                    Paint(graphics, glyph, box, fontSize, brush, bold);
                    graphics.Restore(state);
                }
                else Paint(graphics, glyph, box, fontSize, brush, bold);
            }
            return;
        }
        throw TooLong();
    }

    internal void DrawHorizontal(XGraphics graphics, string text, XRect bounds, double size, XBrush brush, bool bold = false, bool center = false)
    {
        var glyphs = Resolve(text);
        if (glyphs.Count == 0) return;
        var widths = glyphs.Select(g => graphics.MeasureString(g.Text, Font(g.Key, size, bold)).Width).ToArray();
        for (int percent = 100; percent >= 65; percent -= 5)
        {
            double scale = percent / 100d, height = size * scale * 1.15;
            if (height > bounds.Height || widths.Max() * scale > bounds.Width) continue;
            List<(int End, double Width)> lines = [];
            double used = 0;
            for (int i = 0; i < widths.Length; i++)
            {
                if (used + widths[i] * scale > bounds.Width)
                {
                    lines.Add((i, used));
                    used = 0;
                }
                used += widths[i] * scale;
            }
            lines.Add((glyphs.Count, used));
            if (height * lines.Count > bounds.Height) continue;
            double top = bounds.Y + (bounds.Height - lines.Count * height) / 2;
            int index = 0;
            foreach (var line in lines)
            {
                double x = bounds.X + (center ? (bounds.Width - line.Width) / 2 : 0);
                for (; index < line.End; index++)
                {
                    double width = widths[index] * scale;
                    Paint(graphics, glyphs[index], new XRect(x, top, width, height), size * scale, brush, bold);
                    x += width;
                }
                top += height;
            }
            return;
        }
        throw TooLong();
    }

    private void Paint(XGraphics graphics, Glyph glyph, XRect bounds, double size, XBrush brush, bool bold)
    {
        var font = Font(glyph.Key, size, bold);
        if (glyph.Variant == 0)
        {
            graphics.DrawString(glyph.Text, font, brush, bounds, XStringFormats.Center);
            return;
        }
        var events = graphics.PdfPage!.Owner.RenderEvents;
        PdfSharp.Events.RenderTextEventHandler substitute = (_, e) =>
            e.CodePointGlyphIndexPairs[0].GlyphIndex = glyph.Variant;
        events.RenderTextEvent += substitute;
        try { graphics.DrawString(glyph.Text, font, brush, bounds, XStringFormats.Center); }
        finally { events.RenderTextEvent -= substitute; }
    }

    private XFont Font(string key, double size, bool bold)
    {
        if (!fonts.TryGetValue((key, size, bold), out var font))
            fonts[(key, size, bold)] = font = GuidePdfFontResolver.Font(size, key, bold);
        return font;
    }

    private readonly record struct Glyph(string Text, string Key, ushort Variant, bool Substituted);

    private List<Glyph> Resolve(string text)
    {
        var runes = text.ReplaceLineEndings("　").Replace('\t', '　').EnumerateRunes().ToArray();
        var result = new List<Glyph>(runes.Length);
        foreach (var (value, selector) in Characters(runes))
        {
            if (!resolved.TryGetValue((value, selector), out var glyph))
                resolved[(value, selector)] = glyph = FindGlyph(value, selector);
            result.Add(glyph);
            if (!glyph.Substituted) continue;
            if (fallbackCount++ == 0)
            {
                firstSubstitution = glyph.Text;
                warningIndex = warnings.Count;
                warnings.Add("");
            }
        }
        if (fallbackCount > 0)
            warnings[warningIndex] = $"「{firstSubstitution}」など {fallbackCount} 文字は選んだ書体に含まれないため、近い書体で補いました。";
        return result;
    }

    private static IEnumerable<(int Value, int Selector)> Characters(Rune[] text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            int value = text[i].Value;
            int selector = i + 1 < text.Length && IsSelector(text[i + 1].Value) ? text[++i].Value : 0;
            yield return (value, selector);
        }
    }

    private static bool IsSelector(int code) => code is >= 0xfe00 and <= 0xfe0f or >= 0xe0100 and <= 0xe01ef;

    private Glyph FindGlyph(int value, int selector)
    {
        if (value == Rune.ReplacementChar.Value || IsSelector(value)) throw Missing(value);
        for (int i = 0; i <= candidates.Length; i++)
        {
            var face = i == candidates.Length ? null : candidates[i].Font.Value;
            if (i < candidates.Length && face is null) continue;
            var key = face?.Key ?? GuidePdfFontResolver.FamilyName;
            ushort glyph = GlyphHelper.GlyphIndexFromCodePoint(value, Font(key, 10, false));
            ushort variant = 0;
            if (selector != 0)
            {
                if (face is null || !TryVariant(face, value, selector, out variant)) continue;
            }
            if (variant != 0 || glyph != 0) return new(char.ConvertFromUtf32(value), key, variant, i != 0);
        }
        throw Missing(selector == 0 ? value : selector);
    }

    private static bool TryVariant(RegisteredFont face, int value, int selector, out ushort variant)
    {
        variant = 0;
        ReadOnlySpan<byte> map = face.Variations;
        if (map.Length < 10) return false;
        uint count = ReadUInt32BigEndian(map[6..]);
        if (count > (map.Length - 10) / 11) return false;
        for (int i = 10; i < 10 + count * 11; i += 11)
        {
            if (ReadUInt32BigEndian(map[i..]) >> 8 != selector) continue;
            for (int field = 3; field <= 7; field += 4)
            {
                uint start = ReadUInt32BigEndian(map[(i + field)..]);
                if (start == 0 || start > map.Length - 4) continue;
                var rows = map[(int)start..];
                int stride = field == 3 ? 4 : 5;
                uint entries = ReadUInt32BigEndian(rows);
                if (entries > (rows.Length - 4) / stride) return false;
                for (int j = 4; j < 4 + entries * stride; j += stride)
                {
                    int code = (int)(ReadUInt32BigEndian(rows[j..]) >> 8);
                    if (code > value) break;
                    if (field == 3 && value <= code + rows[j + 3]) return true;
                    if (field == 7 && value == code)
                    {
                        variant = ReadUInt16BigEndian(rows[(j + 3)..]);
                        return variant != 0 && variant < face.GlyphCount;
                    }
                }
            }
        }
        return false;
    }

    private static UseCaseException Missing(int value) => new("PDF_MISSING_GLYPH",
        $"印字できない文字（U+{value:X4}）があります。原記載を確認してください。PDFは保存していません。");

    private static UseCaseException TooLong() => new("PDF_TEXT_OVERFLOW",
        "帳票に収まらない文字列があります。出力対象を確認してください。PDFは保存していません。");
}
