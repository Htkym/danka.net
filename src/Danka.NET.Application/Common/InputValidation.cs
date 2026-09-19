using System.Text;

namespace Danka.NET.Application.Common;

internal static class InputValidation
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static void Text(string? value, string label, int maximum, bool required = false)
    {
        if ((required && string.IsNullOrWhiteSpace(value)) || value?.Length > maximum)
            throw new UseCaseException("VALIDATION_FAILED", $"{label}の入力と文字数を確認してください。");
        try { if (value is not null) _ = StrictUtf8.GetByteCount(value); }
        catch (EncoderFallbackException) { throw new UseCaseException("VALIDATION_FAILED", $"{label}に保存できない文字が含まれています。"); }
    }
}
