using System.Text;

namespace Danka.NET.UI.WinUI;

internal sealed class ImeReading
{
    private string? pending;
    private int compositionStart = -1;
    private string name = "";
    private string generated = "";

    public void Start()
    {
        pending = null;
        compositionStart = -1;
    }

    public void Observe(string text, int start, int length)
    {
        if (start < 0 || length <= 0 || start > text.Length - length) return;
        compositionStart = start;
        var fragment = text.Substring(start, length);
        if (fragment.Any(char.IsSurrogate)) return;
        var kana = fragment.Normalize(NormalizationForm.FormKC);
        if (!kana.All(c => c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヶ' or 'ー' or ' ' or '・')) return;
        pending = string.Concat(kana.Select(c => c is >= 'ァ' and <= 'ヶ' ? (char)(c - 0x60) : c));
    }

    public string? Finish(string text, int start, int length, string? reading)
    {
        var syllables = pending;
        if (start == 0 && length == 0 && compositionStart >= 0)
        {
            start = compositionStart;
            length = text.Length - start;
        }
        Start();
        if (string.IsNullOrWhiteSpace(syllables) || length <= 0 || start < 0 || start != text.Length - length ||
            !string.Equals(reading ?? "", generated, StringComparison.Ordinal)) return null;
        var prefix = text[..start];
        if (!prefix.StartsWith(name, StringComparison.Ordinal) || !string.IsNullOrWhiteSpace(prefix[name.Length..])) return null;
        generated += prefix[name.Length..] + syllables;
        name = text;
        return generated;
    }
}
