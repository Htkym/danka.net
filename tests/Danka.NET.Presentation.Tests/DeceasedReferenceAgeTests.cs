using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Dates;
using Danka.NET.Presentation.Deceased;

namespace Danka.NET.Tests;

public sealed class DeceasedReferenceAgeTests
{
    [Fact]
    [Trait("Acceptance", "T-LED-09")]
    public void ConfirmedDatesShowReferenceFullAgeWithoutReplacingOriginalAge()
    {
        var editor = CreateEditor();
        editor.SelectPerson(Person(ConfirmedDate(1950, 3, 2)));
        editor.DeathDate.Load(ConfirmedDate(2020, 3, 1));
        editor.RecordedAgeLabel = "享年";
        editor.RecordedAgeText = "八十一";

        Assert.Contains("69歳", editor.ReferenceFullAgeText);
        Assert.Equal("享年", editor.RecordedAgeLabel);
        Assert.Equal("八十一", editor.RecordedAgeText);

        editor.SelectPerson(Person(null));
        Assert.Contains("生年月日が未登録", editor.ReferenceFullAgeText);
        Assert.Equal("八十一", editor.RecordedAgeText);

        editor.RecordedAgeText = "不詳";
        editor.SelectPerson(Person(ConfirmedDate(1950, 3, 2)));
        Assert.Contains("69歳", editor.ReferenceFullAgeText);
        Assert.Equal("不詳", editor.RecordedAgeText);
    }

    [Fact]
    [Trait("Acceptance", "T-LED-09")]
    public void PartialAndReversedDatesShowWhyAgeCannotBeCalculated()
    {
        var editor = CreateEditor();
        editor.SelectPerson(Person(ConfirmedDate(1950, 3, 2)));
        editor.DeathDate.Load(ConfirmedDate(2020, 3, null));
        Assert.Contains("没年月日が不完全", editor.ReferenceFullAgeText);

        editor.DeathDate.Load(ConfirmedDate(1949, 3, 1));
        Assert.Contains("没年月日が生年月日より前", editor.ReferenceFullAgeText);
    }

    [Fact]
    [Trait("Acceptance", "T-LED-09")]
    public void EditingConfirmedDeathDateDoesNotPresentAnUnconfirmedCalculation()
    {
        var editor = CreateEditor();
        editor.SelectPerson(Person(ConfirmedDate(1950, 3, 2)));
        editor.DeathDate.Load(ConfirmedDate(2020, 3, 1));
        Assert.Contains("69歳", editor.ReferenceFullAgeText);

        editor.DeathDate.DayText = "2";
        Assert.Contains("没年月日を編集中", editor.ReferenceFullAgeText);
        Assert.DoesNotContain("70歳", editor.ReferenceFullAgeText);
    }

    private static DeceasedEditor CreateEditor() => new(null!, null!, null!, null!);

    private static PersonDetails Person(HistoricalDate? birth) =>
        new(Guid.NewGuid(), 1, new PersonInput("架空故人", BirthDate: birth), [], [], false);

    private static HistoricalDate ConfirmedDate(int year, int month, int? day) => new()
    {
        SourceCalendar = CalendarKind.Gregorian,
        GregorianYear = year,
        Month = month,
        Day = day,
        Precision = day.HasValue ? DatePrecision.FullDate : DatePrecision.YearMonth,
        GregorianBasis = GregorianBasis.ExplicitGregorian,
        VerificationStatus = VerificationStatus.Confirmed,
        VerifiedByUserId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        VerifiedAtUtc = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero)
    };
}
