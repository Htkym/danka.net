using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class DeathRegistrationTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();

    [Fact, Trait("Acceptance", "H03")]
    public async Task DeathRegistrationPreservesMembershipsAndRollsBackRepresentativeAndBurialTogether()
    {
        await fixture.SignInAsync();
        var people = new PersonService(fixture.Transactions, fixture.Session);
        var ledger = new DeceasedService(fixture.Transactions, fixture.Session);
        var homes = new HouseholdService(fixture.Transactions, fixture.Session);
        var places = new BurialService(fixture.Transactions, fixture.Session);
        var subject = Guid.NewGuid();
        var replacement = Guid.NewGuid();
        var home = Guid.NewGuid();
        var site = Guid.NewGuid();
        var space = Guid.NewGuid();
        await people.SaveAsync(new(Guid.NewGuid(), subject, 0, new("架空本人", "かくう")));
        await people.SaveAsync(new(Guid.NewGuid(), replacement, 0, new("架空家族")));
        await homes.SaveAsync(new(Guid.NewGuid(), home, 0, new("架空世帯", RepresentativePersonId: subject)));
        await places.SaveSiteAsync(new(Guid.NewGuid(), site, 0, new("架空墓地", BurialSiteKind.Cemetery)));
        var location = Assert.Single(await places.LocationsAsync(site));
        await places.SaveSpaceAsync(new(Guid.NewGuid(), space, 0, new(site, location.Id, "東", BurialSpaceKind.GravePlot, UsageStatus.Vacant)));
        using (var db = fixture.Database.OpenContext())
        {
            db.Add(new DharmaNameRecord { Id = Guid.NewGuid(), PersonId = subject, NameRaw = "生前の法名", SearchKey = "生前の法名" });
            db.SaveChanges();
        }
        await fixture.SignInAsync("editor");
        var profile = await ledger.DeathSubjectAsync(subject);
        Assert.True(Assert.Single(profile.Memberships).IsRepresentative);
        Assert.Equal("生前の法名", profile.DharmaNameRaw);
        var date = new HistoricalDate
        {
            RawText = "2026年", GregorianYear = 2026, Precision = DatePrecision.Year,
            GregorianBasis = GregorianBasis.ExplicitGregorian, SourceCalendar = CalendarKind.Gregorian
        };
        var record = new SaveDeceased(Guid.NewGuid(), Guid.NewGuid(), 0, new(subject, "架空本人", date));
        var request = new RegisterDeath(record, profile.Revision, [new(home, 1, replacement)], new(space, 1, date));
        async Task<string> Reject(RegisterDeath invalid) =>
            (await Assert.ThrowsAsync<UseCaseException>(() => ledger.RegisterDeathAsync(invalid).AsTask())).Code;
        await fixture.SignInAsync("viewer");
        Assert.Equal("ACCESS_DENIED", await Reject(request));
        await fixture.SignInAsync("editor");
        Assert.Equal("SUCCESSOR_REQUIRED", (await Assert.ThrowsAsync<UseCaseException>(() => ledger.SaveAsync(record).AsTask())).Code);
        Assert.Equal("SUCCESSOR_REQUIRED", await Reject(request with { Replacements = [] }));
        Assert.Equal("SUCCESSOR_INVALID", await Reject(request with { Replacements = [new(home, 1, subject)] }));
        Assert.Equal("CONFLICT", await Reject(request with { Replacements = [new(home, 2, replacement)] }));
        Assert.Equal("DATE_ORDER", await Reject(request with { Interment = new(space, 1, date with { GregorianYear = 2025 }) }));
        Assert.Equal("CONFLICT", await Reject(request with { Interment = new(space, 2, date) }));
        Assert.Null(await ledger.GetAsync(record.DeceasedId));
        Assert.Equal(subject, (await homes.GetAsync(home))!.Input.RepresentativePersonId);
        Assert.Empty((await people.GetAsync(replacement))!.Households);
        Assert.Equal(UsageStatus.Vacant, (await places.GetAsync(space))!.Input.UsageStatus);
        using (var db = fixture.Database.OpenContext())
            Assert.False(db.Set<AuditEvent>().Any(row => row.OperationId == record.OperationId));

        var saved = await ledger.RegisterDeathAsync(request);
        Assert.Equal(saved, await ledger.RegisterDeathAsync(request));
        Assert.Equal("OPERATION_MISMATCH", await Reject(request with { Interment = null }));
        var deceased = await ledger.GetAsync(record.DeceasedId);
        Assert.Equal(home, Assert.Single(deceased!.Households).HouseholdId);
        Assert.Equal(profile.DharmaNameRaw, deceased.Input.DharmaNameRaw);
        Assert.Equal(replacement, (await homes.GetAsync(home))!.Input.RepresentativePersonId);
        Assert.Equal("SUCCESSOR_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => homes.SaveAsync(
            new(Guid.NewGuid(), home, 2, new("架空世帯", RepresentativePersonId: subject), "故人を再指定")).AsTask())).Code);
        Assert.Equal(home, Assert.Single((await people.GetAsync(replacement))!.Households).HouseholdId);
        var burial = await places.GetAsync(space);
        Assert.Equal(UsageStatus.InUse, burial!.Input.UsageStatus);
        Assert.Equal(saved.Id, Assert.Single(burial.Interments).Input.DeceasedRecordId);
        using var latest = fixture.Database.OpenContext();
        var events = latest.Set<AuditEvent>().Where(row => row.OperationId == record.OperationId).ToArray();
        Assert.Contains(events, row => row.Action == "ChangeRepresentative" && row.EntityId == home);
        Assert.Contains(events, row => row.EntityType == nameof(IntermentRecord));
        Assert.Contains(events, row => row.EntityType == nameof(DeceasedRecord) && row.EntityId == saved.Id);
        Assert.All(events, row => Assert.Equal(fixture.EditorId, row.ActorUserId));
    }

    [Fact]
    public async Task TranscribedPersonRemainsUncommittedUntilTheWholeRegisterEntryIsValid()
    {
        await fixture.SignInAsync("editor");
        var ledger = new DeceasedService(fixture.Transactions, fixture.Session);
        var person = Guid.NewGuid();
        var entry = new SaveDeceased(Guid.NewGuid(), Guid.NewGuid(), 0, new(person, "原記載の人物", new HistoricalDate { RawText = "嘉永年間" }, "ふりがな"));
        var request = new RegisterDeath(entry, 0, [], new(Guid.NewGuid(), 1, null));
        await Assert.ThrowsAsync<UseCaseException>(() => ledger.RegisterDeathAsync(request).AsTask());
        var roster = new PersonService(fixture.Transactions, fixture.Session);
        Assert.Null(await roster.GetAsync(person));
        Assert.Null(await ledger.GetAsync(entry.DeceasedId));
        var saved = await ledger.RegisterDeathAsync(request with { Interment = null });
        Assert.Equal("ふりがな", (await roster.GetAsync(person))!.Input.ReadingRaw);
        var date = (await ledger.GetAsync(saved.Id))!.Input.DeathDate;
        Assert.Equal("嘉永年間", date.RawText);
        Assert.Null(date.GregorianYear);
        Assert.Equal("DECEASED_ALREADY_EXISTS", (await Assert.ThrowsAsync<UseCaseException>(() => ledger.DeathSubjectAsync(person).AsTask())).Code);
    }

    [Fact]
    public async Task LegacyRepresentativeCanKeepAnExistingDeathRecordWithoutReassigningIt()
    {
        await fixture.SignInAsync("editor");
        var holder = Guid.NewGuid();
        var home = Guid.NewGuid();
        var record = Guid.NewGuid();
        using (var db = fixture.Database.OpenContext())
        {
            db.AddRange(new Person { Id = holder, NameRaw = "旧名義", SearchKey = "旧名義" },
                new Household { Id = home, DisplayNameRaw = "旧名義の世帯", RepresentativePersonId = holder },
                new DeceasedRecord { Id = record, PersonId = holder, SecularNameRaw = "旧名義" });
            db.SaveChanges();
        }
        var ledger = new DeceasedService(fixture.Transactions, fixture.Session);
        var existing = (await ledger.GetAsync(record))!;
        var edit = new SaveDeceased(Guid.NewGuid(), record, existing.Revision, existing.Input with { NoteRaw = "原本と照合" }, "備考追記");
        await ledger.SaveAsync(edit);
        Assert.Equal("原本と照合", (await ledger.GetAsync(record))!.Input.NoteRaw);
        var family = await new HouseholdService(fixture.Transactions, fixture.Session).GetAsync(home);
        Assert.Equal(holder, family!.Input.RepresentativePersonId);
        Assert.Equal("REFERENCE_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => ledger.SaveAsync(edit with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = 2, Input = edit.Input with { PersonId = Guid.NewGuid() }
        }).AsTask())).Code);
    }

    public void Dispose() => fixture.Dispose();
}
