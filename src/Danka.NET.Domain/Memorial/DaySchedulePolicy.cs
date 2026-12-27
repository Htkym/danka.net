using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Memorial;

public sealed record DaySchedulePolicy(bool IncludeDeathDay, int ObonMonth, int ObonDay, bool ObonAfterFortyNine)
{
    private static readonly (string Name, int Day)[] Observances =
    [
        ("初七日", 7), ("二七日", 14), ("三七日", 21), ("四七日", 28), ("五七日", 35), ("六七日", 42),
        ("四十九日", 49), ("百ヶ日", 100)
    ];

    public bool IsValid => ObonMonth is >= 1 and <= 12 && ObonDay >= 1 && ObonDay <= DateTime.DaysInMonth(2001, ObonMonth);

    public IReadOnlyList<(string Label, DateOnly Date)>? Calculate(HistoricalDate death)
    {
        if (!IsValid || death.VerificationStatus != VerificationStatus.Confirmed || death.GetDateOrNull() is not { } date) return null;
        var offset = IncludeDeathDay ? 1 : 0;
        if (date.DayNumber > DateOnly.MaxValue.DayNumber - (100 - offset)) return null;
        var threshold = ObonAfterFortyNine ? date.AddDays(49 - offset) : date;
        var obon = new DateOnly(threshold.Year, ObonMonth, ObonDay);
        if (obon <= threshold)
        {
            if (obon.Year == DateOnly.MaxValue.Year) return null;
            obon = obon.AddYears(1);
        }
        return Observances.Select(day => (day.Name, date.AddDays(day.Day - offset))).Append(("初盆", obon)).ToArray();
    }
}
