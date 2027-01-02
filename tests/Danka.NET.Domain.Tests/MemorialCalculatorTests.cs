using Danka.NET.Domain.Common;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;

namespace Danka.NET.Domain.Tests;

public sealed class MemorialCalculatorTests
{
    [Fact, Trait("Acceptance", "T-MEM-07")]
    public void Input_enumeration_cannot_change_the_validated_rule_snapshot()
    {
        var item = new MemorialRuleItemSnapshot(Guid.NewGuid(), "six", "六回忌", 6, 0, true);
        var items = new List<MemorialRuleItemSnapshot> { item };
        IEnumerable<MemorialInput> InputThatChangesRules()
        {
            items.Add(item);
            yield return Input(YearOnly(2020));
        }

        var result = MemorialCalculator.Calculate(2026, Rule(items: items), InputThatChangesRules(), 1, DateTimeOffset.UnixEpoch);
        Assert.Single(result.Candidates);
        Assert.Equal(2, items.Count);
    }

    [Fact]
    [Trait("Acceptance", "T-MEM-01")]
    public void Legacy_drafts_stay_inactive_while_current_rules_need_no_confirmation()
    {
        var draft = Rule(RuleSetStatus.Draft, LeapDayPolicy.NeedsReview);

        Assert.Throws<DomainValidationException>(() => MemorialCalculator.Calculate(2026, draft, [], 1, DateTimeOffset.UnixEpoch));

        var active = draft with { Status = RuleSetStatus.Confirmed };
        Assert.Single(MemorialCalculator.Calculate(2026, active, [Input(YearOnly(2020))], 1, DateTimeOffset.UnixEpoch).Candidates);
        Assert.Contains((active with { ConfirmedByUserId = Guid.NewGuid() }).Validate(), issue => issue.Code == "RULE_CONFIRMATION_INVALID");
    }

    [Fact]
    [Trait("Acceptance", "T-MEM-02")]
    [Trait("Acceptance", "T-MEM-03")]
    public void Candidate_uses_offset_and_returns_one_stable_distinct_household_set()
    {
        var householdA = new RelatedHousehold(Guid.NewGuid(), "A");
        var householdB = new RelatedHousehold(Guid.NewGuid(), "B");
        var input = Input(YearOnly(2020), [householdB, householdA, householdB]);
        var rule = Rule();

        var batch = MemorialCalculator.Calculate(2026, rule, [input], 7, DateTimeOffset.UnixEpoch);

        var candidate = Assert.Single(batch.Candidates);
        var shuffledCandidate = Assert.Single(MemorialCalculator.Calculate(2026, rule, [input with { Households = new[] { householdA, householdB, householdA } }], 7, DateTimeOffset.UnixEpoch).Candidates);
        Assert.Equal(2020, candidate.DeathYear);
        Assert.Equal(6, candidate.YearOffset);
        Assert.Equal(new[] { householdA.Id, householdB.Id }.OrderBy(id => id), candidate.Households.Select(household => household.Id));
        Assert.Equal(candidate.Households.Select(household => household.Id), shuffledCandidate.Households.Select(household => household.Id));
        Assert.Equal(DateResolution.YearOnly, candidate.DateResolution);
        Assert.Null(candidate.TheoreticalDate);
        Assert.Empty(MemorialCalculator.Calculate(2025, Rule(upperYear: 2025), [input], 7, DateTimeOffset.UnixEpoch).Candidates);
    }

    [Fact]
    [Trait("Acceptance", "T-MEM-04")]
    [Trait("Acceptance", "T-MEM-05")]
    public void Partial_and_unconfirmed_dates_remain_reviewable_while_unknown_dates_are_unresolved()
    {
        var unconfirmed = new HistoricalDate
        {
            SourceCalendar = CalendarKind.Gregorian,
            GregorianYear = 2020,
            Month = 5,
            Precision = DatePrecision.YearMonth,
            GregorianBasis = GregorianBasis.ExplicitGregorian,
        };
        var unknown = new HistoricalDate { RawText = "旧暦のみ", SourceCalendar = CalendarKind.Lunisolar };

        var batch = MemorialCalculator.Calculate(2026, Rule(), [Input(unconfirmed), Input(unknown)], 8, DateTimeOffset.UnixEpoch);

        var candidate = Assert.Single(batch.Candidates);
        Assert.Equal(DateResolution.YearMonthOnly, candidate.DateResolution);
        Assert.Contains("DeathDateNotConfirmed", candidate.ReviewReasons);
        Assert.Equal("DeathYearUnknown", Assert.Single(batch.UnresolvedRecords).Reasons.Single());
    }

    [Theory]
    [InlineData(LeapDayPolicy.NeedsReview, null, null, DateResolution.LeapDayNeedsReview)]
    [InlineData(LeapDayPolicy.February28, 2, 28, DateResolution.Exact)]
    [InlineData(LeapDayPolicy.March01, 3, 1, DateResolution.Exact)]
    [Trait("Acceptance", "T-MEM-06")]
    public void Leap_day_policy_controls_only_the_theoretical_date(LeapDayPolicy policy, int? month, int? day, DateResolution resolution)
    {
        var verifier = Guid.NewGuid();
        var death = DatesAndTextTests.ConfirmedDate(2020, 2, 29, verifier);

        var candidate = Assert.Single(MemorialCalculator.Calculate(2026, Rule(leapDayPolicy: policy), [Input(death)], 9, DateTimeOffset.UnixEpoch).Candidates);

        Assert.Equal(resolution, candidate.DateResolution);
        Assert.Equal(month is null ? null : new DateOnly(2026, month.Value, day!.Value), candidate.TheoreticalDate);
        Assert.Equal(new DateOnly(2020, 2, 29), death.GetDateOrNull());
    }

    [Fact]
    [Trait("Acceptance", "T-MEM-07")]
    public void Duplicate_deceased_inputs_are_rejected_instead_of_being_silently_dropped()
    {
        var item = Input(YearOnly(2020));

        var exception = Assert.Throws<DomainValidationException>(() => MemorialCalculator.Calculate(2026, Rule(), [item, item], 1, DateTimeOffset.UnixEpoch));

        Assert.Contains(exception.Issues, issue => issue.Code == "DECEASED_RECORD_DUPLICATE");
    }

    [Fact]
    [Trait("Acceptance", "T-MEM-02")]
    public void Out_of_range_calculated_year_is_unresolved_without_hiding_a_valid_candidate()
    {
        var items = new[]
        {
            new MemorialRuleItemSnapshot(Guid.NewGuid(), "last-year", "最終年", 1, 0, true),
            new MemorialRuleItemSnapshot(Guid.NewGuid(), "beyond-range", "範囲外", 2, 1, true),
        };

        var batch = MemorialCalculator.Calculate(9999, Rule(upperYear: 9999, items: items), [Input(YearOnly(9998))], 1, DateTimeOffset.UnixEpoch);

        Assert.Single(batch.Candidates);
        Assert.Equal(1, batch.Candidates.Single().YearOffset);
        Assert.Equal("CalculatedTargetYearOutOfRange", Assert.Single(batch.UnresolvedRecords).Reasons.Single());
    }

    [Fact]
    [Trait("Acceptance", "T-MEM-08")]
    public void Negative_input_content_sequence_is_rejected()
    {
        var exception = Assert.Throws<DomainValidationException>(() => MemorialCalculator.Calculate(2026, Rule(), [], -1, DateTimeOffset.UnixEpoch));

        Assert.Contains(exception.Issues, issue => issue.Code == "INPUT_CONTENT_SEQUENCE_INVALID");
    }

    private static MemorialRuleSnapshot Rule(RuleSetStatus status = RuleSetStatus.Confirmed, LeapDayPolicy leapDayPolicy = LeapDayPolicy.NeedsReview, int? upperYear = null, IReadOnlyList<MemorialRuleItemSnapshot>? items = null) => new(
        Guid.NewGuid(), 1, 2020, upperYear ?? 2030, status, leapDayPolicy,
        status == RuleSetStatus.Confirmed ? Guid.NewGuid() : null,
        status == RuleSetStatus.Confirmed ? DateTimeOffset.UnixEpoch : null,
        items ?? [new(Guid.NewGuid(), "memorial-six", "六回忌", 6, 0, true)]);

    private static MemorialInput Input(HistoricalDate date, IReadOnlyList<RelatedHousehold>? households = null) =>
        new(Guid.NewGuid(), "架空太郎", null, date, households ?? []);

    private static HistoricalDate YearOnly(int year) => new()
    {
        SourceCalendar = CalendarKind.Gregorian,
        GregorianYear = year,
        Precision = DatePrecision.Year,
        GregorianBasis = GregorianBasis.ExplicitGregorian,
    };
}
