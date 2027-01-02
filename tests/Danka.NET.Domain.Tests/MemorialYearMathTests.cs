using Danka.NET.Domain.Dates;
using static Danka.NET.Domain.Memorial.MemorialYearMath;

namespace Danka.NET.Domain.Tests;

public sealed class MemorialYearMathTests
{
    [Theory]
    [InlineData(1, 1, "一周忌", "令和八年")]
    [InlineData(3, 2, "三回忌", "令和七年")]
    [InlineData(33, 32, "三十三回忌", "平成七年")]
    [InlineData(37, 36, "三十七回忌", "平成三年")]
    [InlineData(50, 49, "五十回忌", "昭和五十三年")]
    [InlineData(100, 99, "百回忌", "昭和三年")]
    public void DeathYearAndLabelFollowAnniversaryNumber(int number, int offset, string label, string year)
    {
        Assert.Equal(offset, OffsetFromAnniversaryNumber(number));
        Assert.Equal(number, AnniversaryNumberFromOffset(offset));
        Assert.Equal(label, DefaultLabel(number));
        Assert.Equal(year, JapaneseDateFormatter.FormatEraYear(TargetDeathYear(2027, offset)));
    }

    [Fact]
    public void RejectsInvalidAnniversaries()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OffsetFromAnniversaryNumber(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => OffsetFromAnniversaryNumber(1000));
    }
}
