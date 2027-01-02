using System.Text;
using Danka.NET.Domain.Tables;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Danka.NET.Infrastructure.Pdf;

public static class SystemFontCatalog
{
    private static volatile Lazy<Face[]> catalog = new(Discover);

    public static IReadOnlyList<string> Families => catalog.Value.Select(f => f.Family).ToArray();

    public static IReadOnlyList<string> Refresh()
    {
        catalog = new(Discover);
        return Families;
    }

    public static string? ResolveFamily(string? requested, FallbackFontStyle style) =>
        Candidates(requested, style).FirstOrDefault()?.Family;

    internal static IEnumerable<Face> Candidates(string? requested, FallbackFontStyle style)
    {
        var faces = catalog.Value;
        var selected = faces.FirstOrDefault(f => f.Family.Equals(requested, StringComparison.OrdinalIgnoreCase));
        if (selected is not null) yield return selected;
        else if (style is FallbackFontStyle.Brush or FallbackFontStyle.Gothic)
        {
            var match = faces.FirstOrDefault(f => f.Group == (style == FallbackFontStyle.Brush ? 0 : 3));
            if (match is not null) yield return match;
        }
        foreach (var name in new[] { "游明朝", "ＭＳ 明朝", "BIZ UD明朝" })
            if (faces.FirstOrDefault(f => f.Family == name) is { } face && face != selected) yield return face;
        var generic = faces.FirstOrDefault(f => f.Group == 1) ?? faces.FirstOrDefault();
        if (generic is not null) yield return generic;
    }

    internal sealed class Face(string family, int weight, string path, int offset)
    {
        internal string Family => family;
        internal int Weight => weight;
        internal int Group { get; } = family switch
        {
            _ when family.Contains("行書") || family.Contains("楷書") || family.Contains('筆') => 0,
            _ when family.Contains("明朝") || family.Contains("Mincho", StringComparison.OrdinalIgnoreCase) => 1,
            _ when family.Contains("教科書") => 2,
            _ when family.Contains("ゴシック") || family.Contains("Gothic", StringComparison.OrdinalIgnoreCase) => 3,
            _ => 4
        };
        internal Lazy<RegisteredFont?> Font { get; } = new(() =>
        {
            try
            {
                using var file = File.OpenRead(path);
                var face = new TrueTypeFace(file, offset);
                if (face.JapaneseFamily() != family) return null;
                return new RegisteredFont(GuidePdfFontResolver.RegisterSystemFont(face.Extract()), face.Variations(), face.GlyphCount);
            }
            catch (Exception e) when (Unreadable(e)) { return null; }
        });
    }

    internal sealed record RegisteredFont(string Key, byte[] Variations, int GlyphCount);

    private static Face[] Discover()
    {
        if (!OperatingSystem.IsWindows()) return [];
        List<Face> faces = [];
        var system = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var folder in new[] { system, Path.Combine(local, "Microsoft", "Windows", "Fonts") })
        {
            if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) continue;
            string[] files;
            try { files = Directory.GetFiles(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var path in files)
            {
                if (Path.GetExtension(path).ToLowerInvariant() is not (".ttf" or ".ttc")) continue;
                try
                {
                    using var file = File.OpenRead(path);
                    foreach (var offset in TrueTypeFace.Offsets(file))
                    {
                        var face = new TrueTypeFace(file, offset);
                        if (face.JapaneseFamily() is { } family) faces.Add(new(family, face.Weight, path, offset));
                    }
                }
                catch (Exception e) when (Unreadable(e)) { }
            }
        }
        return faces.OrderBy(f => Math.Abs(f.Weight - 400)).DistinctBy(f => f.Family, StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f.Group).ThenBy(f => f.Family, StringComparer.Ordinal).ToArray();
    }

    private static bool Unreadable(Exception e) =>
        e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or OverflowException;
}

internal sealed class TrueTypeFace
{
    private readonly Stream file;
    private readonly byte[] directory;
    private readonly Dictionary<string, (int Offset, int Length)> tables = [];
    private const int MaxSize = 128 * 1024 * 1024;

    internal static int[] Offsets(Stream file)
    {
        if (file.Length > MaxSize) throw new InvalidDataException();
        var header = Read(file, 0, 12);
        if (!header.AsSpan().StartsWith("ttcf"u8)) return [0];
        int count = U32(header, 8);
        if (count is < 1 or > 256) throw new InvalidDataException();
        var data = Read(file, 12, count * 4);
        return Enumerable.Range(0, count).Select(i => U32(data, i * 4)).ToArray();
    }

    internal TrueTypeFace(Stream file, int offset)
    {
        this.file = file;
        var header = Read(file, offset, 12);
        var count = U16(header, 4);
        if (count is 0 or > 512 || U32(header, 0) is not (0x10000 or 0x74727565)) throw new InvalidDataException();
        directory = Read(file, offset, 12 + count * 16);
        for (int i = 12; i < directory.Length; i += 16)
        {
            var tag = Encoding.ASCII.GetString(directory, i, 4);
            int start = U32(directory, i + 8), length = U32(directory, i + 12);
            if (start > file.Length - length || length > MaxSize || !tables.TryAdd(tag, (start, length)))
                throw new InvalidDataException();
        }
    }

    internal int Weight => U16(Table("OS/2"), 4);
    internal int GlyphCount => U16(Table("maxp"), 4);

    internal string? JapaneseFamily()
    {
        if (!tables.ContainsKey("glyf") || !tables.ContainsKey("loca") || !tables.ContainsKey("hmtx")
            || !tables.ContainsKey("hhea") || Table("head").Length < 54 || (U16(Table("OS/2"), 8) & 0x0302) != 0)
            return null;
        var map = CharacterMap(3, 1, 4);
        if (map.IsEmpty) return null;
        var glyphs = GlyphCount;
        foreach (var c in "あ年回表忌院")
        {
            int index = Glyph(map, c);
            if (index == 0 || index >= glyphs) return null;
        }
        var names = Table("name");
        string? family = null;
        int best = -1;
        for (int i = 6; i < 6 + U16(names, 2) * 12; i += 12)
        {
            int kind = U16(names, i + 6);
            if (U16(names, i) != 3 || U16(names, i + 2) is not (1 or 10) || kind is not (1 or 16)) continue;
            int rank = (U16(names, i + 4) switch { 0x0411 => 4, 0x0409 => 2, _ => 0 }) + (kind == 16 ? 1 : 0);
            int length = U16(names, i + 8);
            if (rank <= best || length is 0 or > 512 || length % 2 != 0) continue;
            var name = Encoding.BigEndianUnicode.GetString(names, U16(names, 4) + U16(names, i + 10), length).Trim();
            if (name.Length == 0 || name.Any(char.IsControl) || name.Contains('\ufffd')) continue;
            family = name;
            best = rank;
        }
        return family;
    }

    private static int Glyph(ReadOnlySpan<byte> data, char value)
    {
        int n = U16(data, 6) / 2;
        for (int end = 14; end < 14 + n * 2; end += 2)
        {
            if (value > U16(data, end)) continue;
            int start = end + n * 2 + 2, delta = start + n * 2, range = delta + n * 2;
            int first = U16(data, start), distance = U16(data, range);
            if (value < first) return 0;
            int id = distance == 0 ? value : U16(data, range + distance + (value - first) * 2);
            return id == 0 ? 0 : (id + U16(data, delta)) & 0xffff;
        }
        return 0;
    }

    internal byte[] Variations() => CharacterMap(0, 5, 14).ToArray();

    private ReadOnlySpan<byte> CharacterMap(int platform, int encoding, int format)
    {
        var cmap = Table("cmap");
        for (int i = 4; i < 4 + U16(cmap, 2) * 8; i += 8)
        {
            if (U16(cmap, i) != platform || U16(cmap, i + 2) != encoding) continue;
            var sub = cmap.AsSpan(U32(cmap, i + 4));
            if (U16(sub, 0) == format) return sub[..(format == 4 ? U16(sub, 2) : U32(sub, 2))];
        }
        return [];
    }

    internal byte[] Extract()
    {
        int size = directory.Length;
        foreach (var table in tables.Values)
        {
            size += (table.Length + 3) & ~3;
            if (size > MaxSize) throw new InvalidDataException();
        }
        var font = new byte[size];
        directory.CopyTo(font, 0);
        WriteInt32BigEndian(font, 0x10000);
        int next = directory.Length, adjustment = 0;
        for (int i = 12; i < directory.Length; i += 16)
        {
            int length = U32(directory, i + 12);
            WriteInt32BigEndian(font.AsSpan(i + 8), next);
            file.Position = U32(directory, i + 8);
            file.ReadExactly(font.AsSpan(next, length));
            if (directory.AsSpan(i, 4).SequenceEqual("head"u8))
            {
                if (length < 12) throw new InvalidDataException();
                adjustment = next + 8;
                WriteUInt32BigEndian(font.AsSpan(adjustment), 0);
            }
            next += (length + 3) & ~3;
        }
        if (adjustment == 0) throw new InvalidDataException();
        uint sum = 0;
        for (int i = 0; i < size; i += 4) sum += ReadUInt32BigEndian(font.AsSpan(i));
        WriteUInt32BigEndian(font.AsSpan(adjustment), 0xB1B0AFBA - sum);
        return font;
    }

    private byte[] Table(string tag)
    {
        if (!tables.TryGetValue(tag, out var table) || table.Length > 4 * 1024 * 1024)
            throw new InvalidDataException();
        return Read(file, table.Offset, table.Length);
    }

    private static byte[] Read(Stream file, int start, int length)
    {
        file.Position = start;
        var bytes = new byte[length];
        file.ReadExactly(bytes);
        return bytes;
    }

    private static ushort U16(ReadOnlySpan<byte> data, int offset) => ReadUInt16BigEndian(data[offset..]);
    private static int U32(ReadOnlySpan<byte> data, int offset) => checked((int)ReadUInt32BigEndian(data[offset..]));
}
