using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Dates;

namespace Danka.NET.Application.Import;

internal static partial class CsvDate
{
    internal static HistoricalDate? Parse(string? raw, string? declared)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            if (declared is not null) throw Invalid();
            return null;
        }
        InputValidation.Text(raw, "日付の原記載", 2048);
        var text = raw.Trim().Normalize(NormalizationForm.FormKC);
        if (declared == "原文のみ")
        {
            var calendar = text.StartsWith("旧暦", StringComparison.Ordinal) ? CalendarKind.Lunisolar :
                text is ['明', '治', ..] or ['大', '正', ..] or ['昭', '和', ..] or ['平', '成', ..] or ['令', '和', ..]
                    ? CalendarKind.JapaneseEra : CalendarKind.Unknown;
            return new() { RawText = raw, SourceCalendar = calendar, VerificationStatus = VerificationStatus.NeedsReview };
        }
        var match = Gregorian().Match(text);
        if (!match.Success) throw Invalid();
        var year = Part("year");
        var month = Part("month");
        var day = Part("day");
        var precision = day.HasValue ? DatePrecision.FullDate : month.HasValue ? DatePrecision.YearMonth : DatePrecision.Year;
        var expected = precision switch { DatePrecision.Year => "年", DatePrecision.YearMonth => "年月", _ => "年月日" };
        var date = new HistoricalDate
        {
            RawText = raw, SourceCalendar = CalendarKind.Gregorian, GregorianBasis = GregorianBasis.ExplicitGregorian,
            GregorianYear = year, Month = month, Day = day, Precision = precision
        };
        if (declared is not null && declared != expected || date.Validate().Count != 0) throw Invalid();
        return date;

        int? Part(string name) => match.Groups[name] is { Success: true } part ? int.Parse(part.Value, CultureInfo.InvariantCulture) : null;
    }

    private static UseCaseException Invalid() => new("CSV_DATE",
        "日付と精度（年・年月・年月日）を確認してください。換算前の和暦や旧暦は「原文のみ」を指定してください。");

    [GeneratedRegex(@"^(?<year>[0-9]{4}|[0-9]{1,3}(?=年))(?:年(?:(?<month>[0-9]{1,2})月(?:(?<day>[0-9]{1,2})日)?)?|(?<sep>[-./])(?<month>[0-9]{1,2})(?:\k<sep>(?<day>[0-9]{1,2}))?)?$")]
    private static partial Regex Gregorian();
}
