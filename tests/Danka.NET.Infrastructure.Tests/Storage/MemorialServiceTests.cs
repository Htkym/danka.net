using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Infrastructure.Storage;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class MemorialServiceTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private MemorialService Service => new(fixture.Transactions, fixture.Session, fixture.Clock);

    [Fact, Trait("Acceptance", "T-MEM-01"), Trait("Acceptance", "T-MEM-02"), Trait("Acceptance", "T-MEM-03")]
    public async Task DirectEditImmediatelyChangesCandidatesAndKeepsRelatedHouseholds()
    {
        await fixture.SignInAsync();
        Seed();
        var initial = Assert.Single(await Service.ListAsync());
        Assert.Equal(new[] { 1, 2, 6, 12, 16, 22, 26, 32, 36, 49, 99 }, initial.Snapshot.Items.Select(i => i.YearOffset));
        var days = Assert.IsType<DayRuleDetails>(await Service.GetDayRuleAsync());
        Assert.Equal(new DaySchedulePolicy(true, 8, 13, true), days.Policy);
        await fixture.SignInAsync("editor");
        var ruleId = initial.Id;
        var update = new SaveMemorialRule(Guid.NewGuid(), ruleId, initial.Revision, LeapDayPolicy.February28,
            [25, 3], days.Policy with { ObonMonth = 7 }, days.Version);
        var saved = await Service.SaveAsync(update);
        Assert.Equal(saved, await Service.SaveAsync(update));
        Seed();
        var changed = Assert.Single(await Service.ListAsync());
        Assert.Equal(new[] { "三回忌", "二十五回忌" }, changed.Snapshot.Items.Where(i => i.IsEnabled).Select(i => i.Label));
        Assert.Equal(7, (await Service.GetDayRuleAsync())!.Policy.ObonMonth);
        Assert.Equal(fixture.EditorId, changed.Snapshot.ConfirmedByUserId);
        Assert.Equal(saved.Revision, changed.Revision);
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

        Assert.Empty((await Service.CalculateAsync(2026, ruleId)).Candidates);
        var batch = await Service.CalculateAsync(2044, ruleId);
        var candidate = Assert.Single(batch.Candidates);
        Assert.Equal("二十五回忌", candidate.MemorialLabel);
        Assert.Equal(24, candidate.YearOffset);
        Assert.Equal(2, candidate.Households.Count);
        Assert.Equal(fixture.Clock.GetUtcNow(), batch.GeneratedAtUtc);
    }

    [Fact, Trait("Acceptance", "T-MEM-01"), Trait("Acceptance", "T-MEM-07"), Trait("Acceptance", "T-AUTH-01")]
    public async Task StaleDaySettingsRollBackYearChangesAndViewersCannotEdit()
    {
        Seed();
        await fixture.SignInAsync();
        var active = Assert.Single(await Service.ListAsync());
        var days = (await Service.GetDayRuleAsync())!;
        var request = new SaveMemorialRule(Guid.NewGuid(), active.Id, active.Revision, LeapDayPolicy.March01,
            [1, 3, 100], days.Policy, days.Version);
        await Service.ConfirmDayRuleAsync(new(Guid.NewGuid(), days.Version, days.Policy with { IncludeDeathDay = false }));
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() => Service.SaveAsync(request).AsTask())).Code);
        var unchanged = Assert.Single(await Service.ListAsync());
        Assert.Equal(active.Revision, unchanged.Revision);
        Assert.Equal(active.Snapshot.Items, unchanged.Snapshot.Items);
        Assert.False((await Service.GetDayRuleAsync())!.Policy.IncludeDeathDay);

        await fixture.SignInAsync("viewer");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => Service.SaveAsync(request).AsTask())).Code);
        await fixture.SignInAsync("editor");
        Assert.Equal("VALIDATION_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() =>
            Service.SaveAsync(request with { AnniversaryNumbers = [7, 7] }).AsTask())).Code);
    }

    private void Seed()
    {
        using var db = fixture.Database.OpenContext();
        MemorialDefaults.Seed(db, fixture.AdministratorId, fixture.Clock.GetUtcNow());
        db.SaveChanges();
    }

    public void Dispose() => fixture.Dispose();
}
