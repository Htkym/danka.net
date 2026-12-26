using System.IO.Compression;
using Danka.NET.Domain.Text;

namespace Danka.NET.Application.Ledger;

public static class PostalDirectory
{
    private static readonly Lazy<ZipArchive> Archive = new(() =>
        new ZipArchive(typeof(PostalDirectory).Assembly.GetManifestResourceStream("PostalDirectory.zip")!));

    public static IReadOnlyList<string> Find(string? postalCode)
    {
        if (postalCode is not { Length: >= 7 and <= 64 } || postalCode.Any(char.IsSurrogate)) return [];
        var code = SearchText.Normalize(postalCode);
        if (code.Length != 7 || !code.All(char.IsAsciiDigit)) return [];
        lock (Archive)
        {
            if (Archive.Value.GetEntry(code[..3]) is not { } entry) return [];
            using var reader = new StreamReader(entry.Open());
            List<string> addresses = [];
            while (reader.ReadLine() is { } line)
                if (line.StartsWith(code, StringComparison.Ordinal)) addresses.Add(line[8..]);
            return addresses;
        }
    }

    public static string? Complete(string? postalCode, string? address) =>
        string.IsNullOrWhiteSpace(address) && Find(postalCode) is [var match] ? match : address;
}
