using System.Globalization;

namespace Danka.NET.Domain.Dates;

public static class JapaneseDateFormatter
{
    public static string ToKanjiNumber(int value)
    {
        if (value is < 1 or > 9999) throw new ArgumentOutOfRangeException(nameof(value));
        Span<char> result = stackalloc char[7];
        var length = 0;
        var divisor = 1000;
        for (var i = 0; i < 4; i++, divisor /= 10)
        {
            var digit = value / divisor % 10;
            if (digit == 0) continue;
            if (digit != 1 || divisor == 1) result[length++] = "〇一二三四五六七八九"[digit];
            if (divisor > 1) result[length++] = "千百十"[i];
        }
        return new string(result[..length]);
    }

    public static string FormatEraYear(int gregorianYear, bool kanji = true) =>
        FormatEraYear(new DateOnly(gregorianYear, 12, 31), kanji);

    public static string FormatEraYear(DateOnly date, bool kanji = true)
    {
        var (era, start) = (date.Year * 10000 + date.Month * 100 + date.Day) switch
        {
            >= 20190501 => ("令和", 2019),
            >= 19890108 => ("平成", 1989),
            >= 19261225 => ("昭和", 1926),
            >= 19120730 => ("大正", 1912),
            >= 18680908 => ("明治", 1868),
            _ => ("", 1)
        };
        var year = start == date.Year && era.Length != 0 ? "元" : Number(date.Year - start + 1, kanji);
        return $"{era}{year}年";
    }

    public static string FormatEraYear(HistoricalDate date, bool kanji = true)
    {
        if (date.GregorianYear is not { } year) return date.RawText ?? "";
        if (year < 1868 && !string.IsNullOrWhiteSpace(date.RawText)) return date.RawText;
        return date.Month is { } month
            ? FormatEraYear(new DateOnly(year, month, date.Day ?? DateTime.DaysInMonth(year, month)), kanji)
            : FormatEraYear(year, kanji);
    }

    public static string FormatMonthDay(HistoricalDate date, bool kanji = true) => date switch
    {
        { Precision: DatePrecision.FullDate, Month: { } month, Day: { } day } => $"{Number(month, kanji)}月{Number(day, kanji)}日",
        { Precision: DatePrecision.YearMonth, Month: { } month } => $"{Number(month, kanji)}月",
        _ => ""
    };

    private static string Number(int value, bool kanji) =>
        kanji ? ToKanjiNumber(value) : value.ToString(CultureInfo.InvariantCulture);
}
