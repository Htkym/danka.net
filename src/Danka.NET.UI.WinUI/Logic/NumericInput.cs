using System.Globalization;
using System.Text;

namespace Danka.NET.UI.WinUI;

internal static class NumericInput
{
    public static bool TryParse(string text, out int value)
    {
        value = 0;
        return !text.Any(char.IsSurrogate) &&
            int.TryParse(text.Normalize(NormalizationForm.FormKC), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
