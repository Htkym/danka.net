using System.Globalization;
using System.Text;

namespace Danka.NET.Application.Export;

/// <summary>Writes human-readable CSV while neutralizing spreadsheet formula input.</summary>
public static class SafeCsvWriter
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static void Write(Stream destination, IEnumerable<IReadOnlyList<string?>> rows, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(rows);
        cancellationToken.ThrowIfCancellationRequested();
        destination.Write(Utf8Bom);
        using var writer = new StreamWriter(destination, Utf8, bufferSize: 1024, leaveOpen: true);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (row is null) throw new ArgumentException("A CSV row cannot be null.", nameof(rows));
            for (var index = 0; index < row.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (index > 0) writer.Write(',');
                var value = row[index] ?? string.Empty;
                ValidateUtf16(value);
                writer.Write('"');
                writer.Write(RequiresApostrophe(value) ? "'" : string.Empty);
                writer.Write(value.Replace("\"", "\"\"", StringComparison.Ordinal));
                writer.Write('"');
            }
            writer.Write("\r\n");
        }
        cancellationToken.ThrowIfCancellationRequested();
        writer.Flush();
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static bool RequiresApostrophe(string value)
    {
        if (value.Length > 0 && char.IsControl(value[0])) return true;
        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune) || Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format) continue;
            return rune.Value is '=' or '+' or '-' or '@';
        }
        return false;
    }

    private static void ValidateUtf16(string value)
    {
        try
        {
            _ = Utf8.GetByteCount(value);
        }
        catch (EncoderFallbackException) { throw new ArgumentException("CSV input contains invalid UTF-16.", nameof(value)); }
    }
}
