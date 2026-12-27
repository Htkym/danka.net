using Danka.NET.Domain.Common;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Text;

namespace Danka.NET.Domain.Tests;

public sealed class DatesAndTextTests
{
    [Fact, Trait("Acceptance", "T-LED-02")]
    public void Search_normalizes_hiragana_iteration_marks()
    {
        Assert.Equal("ヽヾ", SearchText.Normalize("ゝゞ"));
    }

    [Fact]
    [Trait("Acceptance", "T-LED-03")]
    public void SearchNormalization_preserves_original_unicode_and_ivs()
    {
        const string original = " 髙﨑\u8fbb\udb40\udd00 ひらがなＡ ";

        var key = SearchText.Normalize(original);

        Assert.Equal("高崎\u8fbb\udb40\udd00ヒラガナA", key);
        Assert.Equal(SearchText.Normalize("齋藤 髙橋 邊邉澤"), SearchText.Normalize("斎藤　高橋辺辺沢"));
        Assert.Equal(SearchText.Normalize("（０３）１２３４−５６７８"), SearchText.Normalize("0312345678"));
        Assert.Equal(" 髙﨑\u8fbb\udb40\udd00 ひらがなＡ ", original);
    }

    [Fact]
    [Trait("Acceptance", "T-LED-06")]
    public void Unknown_date_keeps_raw_text_without_inventing_components()
    {
        var date = new HistoricalDate { RawText = "旧暦不詳" };

        Assert.Empty(date.Validate());
        Assert.Null(date.GetDateOrNull());
        Assert.Equal("旧暦不詳", date.RawText);
    }

    [Fact]
    [Trait("Acceptance", "T-LED-07")]
    public void Invalid_partial_dates_are_diagnosed()
    {
        var date = new HistoricalDate
        {
            SourceCalendar = CalendarKind.Gregorian,
            GregorianYear = 2020,
            Month = 2,
            Day = 30,
            Precision = DatePrecision.FullDate,
            GregorianBasis = GregorianBasis.ExplicitGregorian,
        };

        Assert.Contains(date.Validate(), issue => issue.Code == "DATE_DAY_INVALID");
        Assert.Null(date.GetDateOrNull());
    }

    [Fact]
    [Trait("Acceptance", "T-LED-08")]
    public void Historical_conversion_requires_confirmation_and_basis()
    {
        var date = new HistoricalDate
        {
            RawText = "昭和元年",
            SourceCalendar = CalendarKind.JapaneseEra,
            GregorianYear = 1926,
            Precision = DatePrecision.Year,
            GregorianBasis = GregorianBasis.HumanConfirmedConversion,
        };

        var issues = date.Validate();

        Assert.Contains(issues, issue => issue.Code == "DATE_CONVERSION_NOT_CONFIRMED");
        Assert.Contains(issues, issue => issue.Code == "DATE_CONVERSION_BASIS_REQUIRED");
    }

    [Fact]
    [Trait("Acceptance", "T-LED-09")]
    public void Age_requires_confirmed_full_dates_and_does_not_mutate_them()
    {
        var verifier = Guid.NewGuid();
        var birth = ConfirmedDate(1950, 3, 2, verifier);
        var death = ConfirmedDate(2020, 3, 1, verifier);

        var result = AgeCalculator.Calculate(birth, death);

        Assert.Equal(69, result.Years);
        Assert.Null(result.UnavailableReason);
        Assert.Equal(new DateOnly(1950, 3, 2), birth.GetDateOrNull());
        Assert.Equal(new DateOnly(2020, 3, 1), death.GetDateOrNull());
    }

    [Fact]
    [Trait("Acceptance", "T-LED-07")]
    public void Search_rejects_unpaired_surrogates()
    {
        var exception = Assert.Throws<DomainValidationException>(() => SearchText.Normalize("\ud800"));

        Assert.Contains(exception.Issues, issue => issue.Code == "VALIDATION_FAILED");
    }

    internal static HistoricalDate ConfirmedDate(int year, int month, int day, Guid verifier) => new()
    {
        SourceCalendar = CalendarKind.Gregorian,
        GregorianYear = year,
        Month = month,
        Day = day,
        Precision = DatePrecision.FullDate,
        GregorianBasis = GregorianBasis.ExplicitGregorian,
        VerificationStatus = VerificationStatus.Confirmed,
        VerifiedByUserId = verifier,
        VerifiedAtUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
    };
}
