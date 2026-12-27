using CsCheck;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class DayScheduleTests
{
    [Fact]
    public void CountedIntervalsAndTheFirstEligibleObonFollowTheChosenLocalConvention()
    {
        Gen.Select(Gen.Int[0, DateOnly.MaxValue.DayNumber - 500], Gen.Bool, Gen.Bool, Gen.Int[1, 12], Gen.Int[1, 28])
            .Sample((start, inclusive, after, month, day) =>
            {
                var death = DateOnly.FromDayNumber(start);
                var policy = new DaySchedulePolicy(inclusive, month, day, after);
                var days = policy.Calculate(Confirmed(death))!;
                var expected = new[] { 7, 14, 21, 28, 35, 42, 49, 100 };
                Assert.Equal(expected, days.Take(8).Select(entry => entry.Date.DayNumber - start + (inclusive ? 1 : 0)));
                var threshold = after ? days[6].Date : death;
                var firstObon = Enumerable.Range(1, 366).Select(threshold.AddDays).First(d => d.Month == month && d.Day == day);
                Assert.Equal(("初盆", firstObon), days[8]);
            }, iter: 500);
    }

    [Fact]
    public void NoScheduleForUncertainOrIncompleteDatesAndNoRolloverPastTheDateRange()
    {
        var policy = new DaySchedulePolicy(true, 8, 13, true);
        var leap = Confirmed(new(2024, 2, 29));
        Assert.Null(policy.Calculate(leap with { VerificationStatus = VerificationStatus.Unverified, VerifiedAtUtc = null, VerifiedByUserId = null }));
        Assert.Null(policy.Calculate(leap with { Precision = DatePrecision.YearMonth, Day = null }));
        Assert.Null(policy.Calculate(Confirmed(DateOnly.MaxValue)));
        Assert.False((policy with { ObonMonth = 2, ObonDay = 29 }).IsValid);
        var boundary = Confirmed(new DateOnly(2026, 8, 13).AddDays(-48));
        Assert.Equal(new DateOnly(2027, 8, 13), policy.Calculate(boundary)![8].Date);
        Assert.Equal(new DateOnly(2026, 8, 13), (policy with { ObonAfterFortyNine = false }).Calculate(boundary)![8].Date);
    }

    private static HistoricalDate Confirmed(DateOnly date) => new()
    {
        Precision = DatePrecision.FullDate, SourceCalendar = CalendarKind.Gregorian, GregorianBasis = GregorianBasis.ExplicitGregorian,
        GregorianYear = date.Year, Month = date.Month, Day = date.Day, VerificationStatus = VerificationStatus.Confirmed,
        VerifiedAtUtc = DateTimeOffset.UtcNow, VerifiedByUserId = Guid.NewGuid()
    };
}
