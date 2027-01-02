using CsCheck;
using Danka.NET.Domain.Dates;
using static Danka.NET.Domain.Dates.JapaneseDateFormatter;

namespace Danka.NET.Domain.Tests;

public sealed class JapaneseDateFormatterTests
{
    [Fact]
    public void NumeralsRoundTripAndKeepTheirNumericOrder() =>
        Gen.Int[1, 9998].Sample(value =>
        {
            Assert.Equal(value, Parse(ToKanjiNumber(value)));
            Assert.Equal(value + 1, Parse(ToKanjiNumber(value + 1)));
        }, iter: 10000);

    private static int Parse(string text)
    {
        var result = 0;
        var digit = 0;
        foreach (var glyph in text)
        {
            var unit = glyph switch { '千' => 1000, '百' => 100, '十' => 10, _ => 0 };
            if (unit == 0)
            {
                digit = "〇一二三四五六七八九".IndexOf(glyph);
                Assert.InRange(digit, 1, 9);
                continue;
            }
            Assert.NotEqual(1, digit);
            result += unit * Math.Max(1, digit);
            digit = 0;
        }
        return result + digit;
    }

    [Theory]
    [InlineData(1868, 9, 8, "千八百六十八年", "明治元年")]
    [InlineData(1912, 7, 30, "明治四十五年", "大正元年")]
    [InlineData(1926, 12, 25, "大正十五年", "昭和元年")]
    [InlineData(1989, 1, 8, "昭和六十四年", "平成元年")]
    [InlineData(2019, 5, 1, "平成三十一年", "令和元年")]
    public void FullDateUsesBoundaryWhileYearOnlyUsesNewEra(int year, int month, int day, string before, string after)
    {
        var firstDay = new DateOnly(year, month, day);
        Assert.Equal(before, FormatEraYear(firstDay.AddDays(-1)));
        Assert.Equal(after, FormatEraYear(firstDay));
        Assert.Equal(after, FormatEraYear(year));
    }

    [Fact]
    public void PartialDatesDoNotInventMonthOrDay()
    {
        var date = new HistoricalDate { GregorianYear = 2019, Month = 4, Day = 30, Precision = DatePrecision.FullDate };
        Assert.Equal("平成三十一年", FormatEraYear(date));
        Assert.Equal("四月三十日", FormatMonthDay(date));
        Assert.Equal("4月30日", FormatMonthDay(date, false));
        Assert.Equal("四月", FormatMonthDay(date with { Day = null, Precision = DatePrecision.YearMonth }));
        Assert.Empty(FormatMonthDay(new HistoricalDate { GregorianYear = 2027, Precision = DatePrecision.Year }));
        Assert.Equal("幕末", FormatEraYear(new HistoricalDate { GregorianYear = 1860, RawText = "幕末" }));
        Assert.Equal("令和9年", FormatEraYear(2027, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => ToKanjiNumber(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ToKanjiNumber(10000));
    }
}
