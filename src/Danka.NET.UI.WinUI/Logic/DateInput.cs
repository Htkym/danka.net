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
    public int? ReferenceYear { get; init; }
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
            ? Parse(raw).Proposal : null,
        ReferenceYear = value is { Precision: DatePrecision.Unknown, RawText: { } original }
            ? Parse(original).ReferenceYear : null
    };

    [GeneratedRegex(@"^(?<era>明治|大正|昭和|平成|令和|[MTSHR]|寛政|享和|文化|文政|天保|弘化|嘉永|安政|万延|文久|元治|慶応|慶應)?(?<year>元|[0-9]{1,4})(?:年(?:(?<month>[0-9]{1,2})月(?:(?<day>[0-9]{1,2})日)?)?|(?<sep>[-./])(?<month>[0-9]{1,2})(?:\k<sep>(?<day>[0-9]{1,2}))?)?$")]
    private static partial Regex DatePattern();

    [GeneratedRegex("[〇零一二三四五六七八九十]+")]
    private static partial Regex JapaneseNumber();

    private static string Digits(Match match)
    {
        var digits = match.Value.Replace('零', '〇');
        var ten = digits.IndexOf('十');
        if (ten < 0) return string.Concat(digits.Select(c => (char)('0' + "〇一二三四五六七八九".IndexOf(c))));
        if (ten > 1 || digits.Length > ten + 2 || digits.LastIndexOf('十') != ten || digits.Contains('〇')) return match.Value;
        var tens = ten == 0 ? 1 : "〇一二三四五六七八九".IndexOf(digits[0]);
        var units = ten == digits.Length - 1 ? 0 : "〇一二三四五六七八九".IndexOf(digits[^1]);
        return (10 * tens + units).ToString(CultureInfo.InvariantCulture);
    }

    private static (int Start, int Last) TraditionalYears(string era) => era switch
    {
        "寛政" => (1789, 1801), "享和" => (1801, 1804), "文化" => (1804, 1818),
        "文政" => (1818, 1830), "天保" => (1830, 1844), "弘化" => (1844, 1848),
        "嘉永" => (1848, 1854), "安政" => (1854, 1860), "万延" => (1860, 1861),
        "文久" => (1861, 1864), "元治" => (1864, 1865), "慶応" or "慶應" => (1865, 1868),
        "明治" => (1868, 1872), _ => default
    };

    public static DateInput Parse(string raw)
    {
        if (raw.Length == 0) return new();
        var unresolved = new DateInput { Raw = raw, Verification = VerificationStatus.NeedsReview };
        if (raw.Length > 64 || raw.Any(char.IsSurrogate)) return unresolved;
        var normalized = JapaneseNumber().Replace(raw.Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant(), Digits);
        var match = DatePattern().Match(normalized);
        if (!match.Success) return unresolved;
        var era = match.Groups["era"].Value switch
        {
            "M" => "明治", "T" => "大正", "S" => "昭和", "H" => "平成", "R" => "令和", var name => name
        };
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
            var (first, last) = TraditionalYears(era);
            if (first > 0 && (era != "明治" || year <= 5))
            {
                int reference = first + year - 1;
                return reference > last || month.Length != 0 && int.Parse(month) is < 1 or > 12 ||
                    day.Length != 0 && int.Parse(day) is < 1 or > 30 ? unresolved :
                    unresolved with { ReferenceYear = reference };
            }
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

    public DateInput ConfirmConversion(string evidence, DateTimeOffset time) =>
        Proposal is { } date && !string.IsNullOrWhiteSpace(evidence) ? date with
        {
            Note = evidence, Verification = VerificationStatus.Confirmed, VerifiedAt = time.ToUniversalTime()
        } : this;

    public DateInput Revise() => this with
    {
        Verification = Verification == VerificationStatus.Confirmed ? VerificationStatus.NeedsReview : Verification,
        VerifiedBy = null, VerifiedAt = null, Proposal = null, ReferenceYear = null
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

    private DateOnly? PreviewDate()
    {
        if (Precision != DatePrecision.FullDate ||
            Basis != GregorianBasis.ExplicitGregorian && Verification != VerificationStatus.Confirmed ||
            !NumericInput.TryParse(Year, out var year) || year is < 1 or > 9999 ||
            !NumericInput.TryParse(Month, out var month) || month is < 1 or > 12 ||
            !NumericInput.TryParse(Day, out var day) || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        return new DateOnly(year, month, day);
    }

    public string? AgeOn(HistoricalDate? death, DateOnly today)
    {
        var end = death is null ? today : From(death).PreviewDate();
        if (PreviewDate() is not { } birth || end is null) return null;
        var age = AgeCalculator.Between(birth, end.Value);
        var basis = death is null ? "本日" : "没日";
        return age.Years is { } years ? $"参考満年齢　{years}歳（{basis}時点）" : $"生年月日が{basis}より後です。";
    }

    public string ReferenceAge(HistoricalDate? birth, HistoricalDate? savedDeath)
    {
        if (IsEmpty) return "参考満年齢　没年月日が未入力";
        if (savedDeath is null || this != From(savedDeath))
        {
            if (From(birth).PreviewDate() is { } start && PreviewDate() is { } end)
                return AgeCalculator.Between(start, end).Years is { } age ? $"参考満年齢　{age}歳（編集中）" : "参考満年齢　没年月日が生年月日より前";
            return "参考満年齢　生年月日と没年月日を確認してください。";
        }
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
        NumericInput.TryParse(text, out var result) ? result : throw new UseCaseException("DATE_INVALID", "年月日は数字で入力してください。");

    public override string ToString() => nameof(DateInput);
}
