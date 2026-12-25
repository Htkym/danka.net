using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Danka.NET.Application.Common;
using Danka.NET.Domain.Dates;

namespace Danka.NET.UI.WinUI;

internal sealed partial record DateInput
{
    public string Raw { get; init; } = "";
    public CalendarKind Calendar { get; init; } = CalendarKind.Unknown;
    public DatePrecision Precision { get; init; }
    public string Year { get; init; } = "";
    public string Month { get; init; } = "";
    public string Day { get; init; } = "";
    public GregorianBasis Basis { get; init; }
    public string Note { get; init; } = "";
    public VerificationStatus Verification { get; init; }
    public Guid? VerifiedBy { get; init; }
    public DateTimeOffset? VerifiedAt { get; init; }
    public DateInput? Proposal { get; init; }
    private HistoricalDate? Original { get; init; }
    public bool IsEmpty => Original is null && Raw.Length == 0 && Year.Length == 0 && Month.Length == 0 && Day.Length == 0
        && Note.Length == 0 && Calendar == CalendarKind.Unknown && Precision == DatePrecision.Unknown
        && Basis == GregorianBasis.None && Verification == VerificationStatus.Unverified;

    public static DateInput From(HistoricalDate? value) => value is null ? new() : new()
    {
        Original = value,
        Raw = value.RawText ?? "",
        Calendar = value.SourceCalendar,
        Precision = value.Precision,
        Year = value.GregorianYear?.ToString() ?? "",
        Month = value.Month?.ToString() ?? "",
        Day = value.Day?.ToString() ?? "",
        Basis = value.GregorianBasis,
        Note = value.BasisNoteRaw ?? "",
        Verification = value.VerificationStatus,
        VerifiedBy = value.VerifiedByUserId,
        VerifiedAt = value.VerifiedAtUtc,
        Proposal = value is { SourceCalendar: CalendarKind.JapaneseEra, Precision: DatePrecision.Unknown, RawText: { } raw }
            ? Parse(raw).Proposal : null
    };

    [GeneratedRegex(@"^(?<era>明治|大正|昭和|平成|令和|寛政)?(?<year>元|[0-9]{1,4})(?:年(?:(?<month>[0-9]{1,2})月(?:(?<day>[0-9]{1,2})日)?)?|(?<sep>[-./])(?<month>[0-9]{1,2})(?:\k<sep>(?<day>[0-9]{1,2}))?)?$")]
    private static partial Regex DatePattern();

    public static DateInput Parse(string raw)
    {
        if (raw.Length == 0) return new();
        var unresolved = new DateInput { Raw = raw, Verification = VerificationStatus.NeedsReview };
        if (raw.Length > 64 || raw.Any(char.IsSurrogate)) return unresolved;
        var normalized = raw.Trim().Normalize(NormalizationForm.FormKC);
        var match = DatePattern().Match(normalized);
        if (!match.Success) return unresolved;
        var era = match.Groups["era"].Value;
        var yearText = match.Groups["year"].Value;
        var month = match.Groups["month"].Value;
        var day = match.Groups["day"].Value;
        var japanese = era.Length > 0;
        if (japanese) unresolved = unresolved with { Calendar = CalendarKind.JapaneseEra };
        if (!japanese && (yearText == "元" || yearText.Length < 4 && !normalized.Contains('年'))) return unresolved;
        var year = yearText == "元" ? 1 : int.Parse(yearText, CultureInfo.InvariantCulture);
        if (year < 1) return unresolved;
        if (japanese)
        {
            var (start, end) = era switch
            {
                "令和" => (new DateOnly(2019, 5, 1), DateOnly.MaxValue),
                "平成" => (new DateOnly(1989, 1, 8), new DateOnly(2019, 4, 30)),
                "昭和" => (new DateOnly(1926, 12, 25), new DateOnly(1989, 1, 7)),
                "大正" => (new DateOnly(1912, 7, 30), new DateOnly(1926, 12, 24)),
                "明治" => (new DateOnly(1868, 1, 1), new DateOnly(1912, 7, 29)),
                _ => (DateOnly.MinValue, DateOnly.MinValue)
            };
            year += start.Year - 1;
            if (year < 1873 || year > end.Year) return unresolved;

            if (month.Length > 0)
            {
                var key = year * 10000 + int.Parse(month) * 100 + (day.Length == 0 ? 0 : int.Parse(day));
                if (key + (day.Length == 0 ? 31 : 0) < start.Year * 10000 + start.Month * 100 + start.Day ||
                    key > end.Year * 10000 + end.Month * 100 + end.Day) return unresolved;
            }
        }

        var m = month.Length == 0 ? (int?)null : int.Parse(month);
        var d = day.Length == 0 ? (int?)null : int.Parse(day);
        if (m is < 1 or > 12 || d is < 1 || (d.HasValue && d.Value > DateTime.DaysInMonth(year, m!.Value))) return unresolved;
        var proposed = new DateInput
        {
            Raw = raw, Calendar = japanese ? CalendarKind.JapaneseEra : CalendarKind.Gregorian,
            Precision = d.HasValue ? DatePrecision.FullDate : m.HasValue ? DatePrecision.YearMonth : DatePrecision.Year,
            Year = year.ToString(), Month = m?.ToString() ?? "", Day = d?.ToString() ?? "",
            Basis = japanese ? GregorianBasis.HumanConfirmedConversion : GregorianBasis.ExplicitGregorian,
            Verification = japanese ? VerificationStatus.NeedsReview : VerificationStatus.Unverified
        };
        return japanese ? unresolved with { Proposal = proposed } : proposed;
    }

    public string Preview
    {
        get
        {
            if (IsEmpty) return "照合・根拠を編集";
            if (Proposal is { } proposed) return $"和暦 → {proposed.Parts}・未確認";
            if (Precision == DatePrecision.Unknown || Year.Length == 0) return "原記載のみ・要照合";
            var status = Verification switch
            {
                VerificationStatus.Confirmed => "確認済み",
                VerificationStatus.NeedsReview => "要照合",
                _ => "未確認"
            };
            return $"{Parts}・{status}";
        }
    }

    private string Parts => Precision switch
    {
        DatePrecision.Year => $"{Year}年（年のみ）",
        DatePrecision.YearMonth => $"{Year}年{Month}月（年月）",
        _ => $"{Year}年{Month}月{Day}日"
    };

    public DateInput Revise() => this with
    {
        Verification = Verification == VerificationStatus.Confirmed ? VerificationStatus.NeedsReview : Verification,
        VerifiedBy = null, VerifiedAt = null, Proposal = null
    };

    public HistoricalDate? ToDate(Guid actor)
    {
        if (IsEmpty) return null;
        if (Original is not null && this == From(Original)) return Original;
        var value = new HistoricalDate
        {
            RawText = Raw.Length == 0 ? null : Raw,
            SourceCalendar = Calendar, Precision = Precision,
            GregorianYear = Number(Year), Month = Number(Month), Day = Number(Day),
            GregorianBasis = Basis, BasisNoteRaw = Note.Length == 0 ? null : Note,
            VerificationStatus = Verification, VerifiedAtUtc = VerifiedAt,
            VerifiedByUserId = Verification == VerificationStatus.Confirmed ? VerifiedBy ?? actor : null
        };
        if (value.Validate().Count != 0)
            throw new UseCaseException("DATE_INVALID", "暦・精度・年月日を確認してください。和暦などの換算には根拠の入力と確認が必要です。");
        return value;
    }

    public string ReferenceAge(HistoricalDate? birth, HistoricalDate? savedDeath)
    {
        if (IsEmpty) return "参考満年齢　没年月日が未入力";
        if (savedDeath is null || this != From(savedDeath)) return "参考満年齢　没年月日を編集中。保存後に算定します。";
        var result = AgeCalculator.Calculate(birth, savedDeath);
        var text = result.Years is { } years ? $"{years}歳" : result.UnavailableReason switch
        {
            "BirthDateMissing" => "生年月日が未登録",
            "BirthDateNotConfirmed" => "生年月日が未確認",
            "DeathDateNotConfirmed" => "没年月日が未確認",
            "DeathBeforeBirth" => "没年月日が生年月日より前",
            "BirthDateIncompleteOrInvalid" => "生年月日が不完全",
            _ => "没年月日が不完全"
        };
        return $"参考満年齢　{text}";
    }

    private static int? Number(string text) => string.IsNullOrWhiteSpace(text) ? null :
        int.TryParse(text, out var result) ? result : throw new UseCaseException("DATE_INVALID", "年月日は半角数字で入力してください。");

    public override string ToString() => nameof(DateInput);
}
