using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class MemorialServiceTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private MemorialService Service => new(fixture.Transactions, fixture.Session, fixture.Clock);

    [Fact, Trait("Acceptance", "T-MEM-01"), Trait("Acceptance", "T-MEM-02"), Trait("Acceptance", "T-MEM-03")]
    public async Task ConfirmedExplicitRuleCalculatesOneCandidateWithAllRelatedHouseholds()
    {
        await fixture.SignInAsync();
        var ruleId = Guid.NewGuid();
        var item = new MemorialRuleItemSnapshot(Guid.NewGuid(), "six", "六回忌", 6, 0, true);
        var draft = new SaveMemorialRule(Guid.NewGuid(), ruleId, 0, "fixture", 1, "架空規則", 2020, 2030, LeapDayPolicy.NeedsReview, [item]);
        var created = await Service.SaveAsync(draft);
        var confirmed = await Service.SetStatusAsync(new(Guid.NewGuid(), ruleId, created.Revision, RuleSetStatus.Confirmed, "架空資料を確認"));

        var people = new PersonService(fixture.Transactions, fixture.Session, fixture.Clock);
        var deceased = new DeceasedService(fixture.Transactions, fixture.Session, fixture.Clock);
        var households = new HouseholdService(fixture.Transactions, fixture.Session, fixture.Clock);
        var firstHouseholdId = Guid.NewGuid();
        var secondHouseholdId = Guid.NewGuid();
        await households.SaveAsync(new(Guid.NewGuid(), firstHouseholdId, 0, new("架空世帯一")));
        await households.SaveAsync(new(Guid.NewGuid(), secondHouseholdId, 0, new("架空世帯二")));
        var personId = Guid.NewGuid();
        await people.SaveAsync(new(Guid.NewGuid(), personId, 0, new("架空故人")));
        var record = new SaveDeceased(Guid.NewGuid(), Guid.NewGuid(), 0,
            new(personId, "架空故人", new HistoricalDate
            {
                SourceCalendar = CalendarKind.Gregorian,
                GregorianYear = 2020,
                Precision = DatePrecision.Year,
                GregorianBasis = GregorianBasis.ExplicitGregorian
            }))
        {
            Households = [new(Guid.NewGuid(), firstHouseholdId), new(Guid.NewGuid(), secondHouseholdId)]
        };
        await deceased.SaveAsync(record);

        var batch = await Service.CalculateAsync(2026, ruleId);
        var candidate = Assert.Single(batch.Candidates);
        Assert.Equal(item.Id, candidate.RuleItemId);
        Assert.Equal(6, candidate.YearOffset);
        Assert.Equal(2, candidate.Households.Count);
        Assert.Equal(fixture.Clock.GetUtcNow(), batch.GeneratedAtUtc);
        var details = Assert.Single(await Service.ListAsync());
        Assert.Equal(confirmed.Revision, details.Revision);
        Assert.Equal(fixture.AdministratorId, details.Snapshot.ConfirmedByUserId);
        Assert.Equal("架空資料を確認", details.ConfirmationNoteRaw);
    }

    [Fact, Trait("Acceptance", "T-MEM-01"), Trait("Acceptance", "T-MEM-07"), Trait("Acceptance", "T-AUTH-01")]
    public async Task RetiredRulePreservesConfirmationButCannotBeEditedOrReactivated()
    {
        await fixture.SignInAsync();
        var ruleId = Guid.NewGuid();
        var draft = new SaveMemorialRule(Guid.NewGuid(), ruleId, 0, "fixture", 1, "架空規則", 2020, null, LeapDayPolicy.February28,
            [new(Guid.NewGuid(), "first", "一周忌", 1, 0, true)]);
        var created = await Service.SaveAsync(draft);
        var confirmed = await Service.SetStatusAsync(new(Guid.NewGuid(), ruleId, created.Revision, RuleSetStatus.Confirmed, "確認済み"));
        var retired = await Service.SetStatusAsync(new(Guid.NewGuid(), ruleId, confirmed.Revision, RuleSetStatus.Retired, "適用終了"));

        var details = Assert.Single(await Service.ListAsync());
        Assert.Equal(RuleSetStatus.Retired, details.Snapshot.Status);
        Assert.Equal(fixture.AdministratorId, details.Snapshot.ConfirmedByUserId);
        Assert.Equal("確認済み", details.ConfirmationNoteRaw);
        Assert.Equal("RULE_FINALIZED", (await Assert.ThrowsAsync<UseCaseException>(() => Service.SaveAsync(draft with { OperationId = Guid.NewGuid(), ExpectedRevision = retired.Revision, Reason = "修正不可" }).AsTask())).Code);
        Assert.Equal("RULE_FINALIZED", (await Assert.ThrowsAsync<UseCaseException>(() => Service.SetStatusAsync(new(Guid.NewGuid(), ruleId, retired.Revision, RuleSetStatus.Confirmed, "再確認")).AsTask())).Code);
        Assert.Equal("MEMORIAL_CALCULATION_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => Service.CalculateAsync(2021, ruleId).AsTask())).Code);
    }

    public void Dispose() => fixture.Dispose();
}
