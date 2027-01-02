using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Import;

internal sealed record CsvDocument(CsvImportKind Kind, string EncodingName, string Digest,
    ImmutableArray<string> Headers, ImmutableArray<CsvPreviewRow> Rows, bool IgnoredHouseholdReading)
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932,
        EncoderFallback.ExceptionFallback, new DecoderReplacementFallback("\ufffd"))!;

    internal static CsvDocument Read(CsvImportKind kind, ReadOnlySpan<byte> bytes,
        IReadOnlyDictionary<string, string> mapping, CancellationToken token)
    {
        var layout = CsvLayout.For(kind);
        var headers = layout.Headers;
        var names = headers.ToArray();
        var mapped = new HashSet<int>();
        foreach (var (target, source) in mapping)
        {
            var index = headers.IndexOf(Header(target));
            if (index < 0 || !mapped.Add(index) || string.IsNullOrWhiteSpace(source)) throw InvalidMapping();
            names[index] = Header(source);
        }
        if (names.Distinct().Count() != names.Length) throw InvalidMapping();
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var encoding = DetectEncoding(bytes);
        var text = encoding.GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[3..] : bytes);
        using var records = Records(text, token).GetEnumerator();
        var rows = ImmutableArray.CreateBuilder<CsvPreviewRow>();
        var ignoredReading = false;
        if (records.MoveNext())
        {
            var first = records.Current;
            var problems = first.Errors.ToBuilder();
            var fields = first.Fields.Select(field => Header(field.Trim())).ToArray();
            if (fields.Distinct().Count() != fields.Length) problems.Add("見出しの列名が重複しています。");
            ignoredReading = kind == CsvImportKind.Household && fields.Contains("読み") && !names.Contains("読み");
            if (fields.Except(names).Any(field => !ignoredReading || field != "読み")) problems.Add("未対応の列があります。テンプレートの見出しを確認してください。");
            var positions = names.Select(name => Array.IndexOf(fields, name)).ToArray();
            for (var i = 0; i < layout.Required.Length; i++)
                if (positions[i] < 0) problems.Add($"必須列「{headers[i]}」がありません。");
            if (problems.Count > 0) rows.Add(first with { Errors = problems.ToImmutable() });
            while (records.MoveNext())
            {
                token.ThrowIfCancellationRequested();
                var source = records.Current;
                if (rows.Count >= 50000) throw new UseCaseException("CSV_TOO_LARGE", "データは5万行以内に分けて取り込んでください。");
                var errors = source.Errors.ToBuilder();
                if (source.Fields.Length != fields.Length) errors.Add("列数が見出しと一致しません。");
                var values = ImmutableArray.CreateBuilder<string>(headers.Length);
                for (var i = 0; i < headers.Length; i++)
                {
                    var index = positions[i];
                    var value = index >= 0 && index < source.Fields.Length ? source.Fields[index] : "";
                    if (i < layout.Required.Length && string.IsNullOrWhiteSpace(value)) errors.Add($"{headers[i]}は必須です。");
                    values.Add(value);
                }
                rows.Add(new(source.Line, values.MoveToImmutable(), errors.ToImmutable()));
            }
        }
        if (rows.Count == 0) rows.Add(new(1, [], ["見出しに続けてデータを入力してください。"]));
        return new(kind, encoding == ShiftJis ? "Shift_JIS" : "UTF-8", digest, headers, rows.ToImmutable(), ignoredReading);
    }

    private static string Header(string value) => value switch
    {
        "地区コード" => "地区",
        "区分コード" => "区分",
        "法名" => "戒名・法名",
        "法名読み" => "戒名・法名読み",
        "生前法名" => "生前戒名・法名",
        _ => value
    };

    private static UseCaseException InvalidMapping() => new("CSV_MAPPING", "列名の対応を重複しないように指定してください。");

    private static Encoding DetectEncoding(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) return Encoding.UTF8;
        var end = bytes.IndexOfAny((byte)'\r', (byte)'\n');
        var first = end < 0 ? bytes : bytes[..end];
        try
        {
            StrictUtf8.GetCharCount(first.IndexOfAnyInRange((byte)0x80, byte.MaxValue) >= 0 ? first : bytes);
            return Encoding.UTF8;
        }
        catch (DecoderFallbackException) { return ShiftJis; }
    }

    private static bool Unreadable(string text)
    {
        foreach (var rune in text.EnumerateRunes())
            if (rune.Value == 0xfffd || Rune.GetUnicodeCategory(rune) == UnicodeCategory.PrivateUse ||
                Rune.IsControl(rune) && rune.Value is not ('\r' or '\n' or '\t')) return true;
        if (text.Length < 4 || !text.AsSpan().ContainsAny("縺繧譁蜿莨驥鬥螟螳")) return false;
        try
        {
            var encoded = ShiftJis.GetBytes(text);
            try { return StrictUtf8.GetString(encoded).Any(c => c >= '\u3000'); }
            finally { CryptographicOperations.ZeroMemory(encoded); }
        }
        catch (ArgumentException) { return false; }
    }

    private static IEnumerable<CsvPreviewRow> Records(string text, CancellationToken token)
    {
        var line = 1;
        var index = 0;
        while (index < text.Length)
        {
            token.ThrowIfCancellationRequested();
            var start = line;
            var fields = ImmutableArray.CreateBuilder<string>();
            var errors = ImmutableArray.CreateBuilder<string>();
            var field = new StringBuilder();
            var quoted = false;
            var closed = false;
            var malformed = false;
            while (true)
            {
                if ((index & 16383) == 0) token.ThrowIfCancellationRequested();
                var end = index == text.Length;
                var c = end ? '\0' : text[index++];
                if (c == '\n' || c == '\r' && (index == text.Length || text[index] != '\n')) line++;
                if (end || !quoted && c is ',' or '\n' or '\r')
                {
                    if (fields.Count >= 64) throw new UseCaseException("CSV_TOO_WIDE", "列数が多すぎます。区切り記号と見出しを確認してください。");
                    fields.Add(field.ToString());
                    field.Clear();
                    closed = false;
                    if (c == ',') continue;
                    if (c == '\r' && index < text.Length && text[index] == '\n') { index++; line++; }
                    break;
                }
                if (c == '"')
                {
                    if (quoted && index < text.Length && text[index] == '"') { field.Append('"'); index++; }
                    else if (quoted) { quoted = false; closed = true; }
                    else if (closed || field.Length != 0) { malformed = true; field.Append(c); }
                    else quoted = true;
                    continue;
                }
                if (closed) malformed = true;
                field.Append(c);
            }
            if (quoted || malformed) errors.Add("二重引用符の閉じ方を確認してください。");
            if (fields.Any(Unreadable)) errors.Add("文字化け、未対応の外字、または制御文字があります。元データと文字コードを確認してください。");
            yield return new(start, fields.ToImmutable(), errors.ToImmutable());
        }
    }
}
