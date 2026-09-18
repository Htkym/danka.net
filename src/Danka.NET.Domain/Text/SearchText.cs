using System.Text;
using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Text;

public static class SearchText
{
    public const int Version = 1;

    public static string Normalize(string? value)
    {
        if (value is null) return string.Empty;
        if (!HasValidUtf16(value))
            throw DomainValidation.Exception("VALIDATION_FAILED", "value", "The text contains invalid UTF-16.");

        var normalized = value.Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant();
        var characters = normalized.ToCharArray();
        for (var index = 0; index < characters.Length; index++)
        {
            if (characters[index] is >= '\u3041' and <= '\u3096' or '\u309d' or '\u309e') characters[index] = (char)(characters[index] + 0x60);
        }
        return new string(characters);
    }

    private static bool HasValidUtf16(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            if (!char.IsSurrogate(value[index])) continue;
            if (!char.IsHighSurrogate(value[index]) || ++index >= value.Length || !char.IsLowSurrogate(value[index])) return false;
        }
        return true;
    }
}
