using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class PeopleServiceTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private PersonService People => new(fixture.Transactions, fixture.Session, fixture.Clock);
    private DeceasedService Deceased => new(fixture.Transactions, fixture.Session, fixture.Clock);

    [Fact, Trait("Acceptance", "T-LED-02"), Trait("Acceptance", "T-LED-03"), Trait("Acceptance", "T-LED-05")]
    public async Task RawNamesPartialDatesAndIndependentMultipleHouseholdsRoundTripWithIdempotency()
    {
        await fixture.SignInAsync();
        var households = new HouseholdService(fixture.Transactions, fixture.Session, fixture.Clock);
        var home1 = Guid.NewGuid(); var home2 = Guid.NewGuid();
        await households.SaveAsync(new(Guid.NewGuid(), home1, 0, new("架空家一")));
        await households.SaveAsync(new(Guid.NewGuid(), home2, 0, new("架空家二")));
        var birth = new HistoricalDate { RawText = "元年頃", GregorianYear = 1926, Precision = DatePrecision.Year, SourceCalendar = CalendarKind.JapaneseEra, GregorianBasis = GregorianBasis.HumanConfirmedConversion, VerificationStatus = VerificationStatus.Confirmed, BasisNoteRaw = "架空の照合資料", VerifiedByUserId = Guid.NewGuid(), VerifiedAtUtc = DateTimeOffset.MinValue };
        var person = new SavePerson(Guid.NewGuid(), Guid.NewGuid(), 0, new("  辻\U000E0100 𠮷  ", BirthDate: birth, NoteRaw: "原文\r\n=保持"))
        {
            Aliases = [new(Guid.NewGuid(), AliasKind.FormerSurname, "渡邊", "わたなべ")],
            Households = [new(Guid.NewGuid(), home1, "親族")]
        };
        var saved = await People.SaveAsync(person);
        Assert.Equal(saved, await People.SaveAsync(person));
        var found = Assert.Single(await People.SearchAsync("ﾜﾀﾅﾍﾞ"));
        Assert.Equal(person.Input.NameRaw, found.Input.NameRaw); Assert.Equal(person.Input.NoteRaw, found.Input.NoteRaw);
        Assert.Equal(fixture.AdministratorId, found.Input.BirthDate!.VerifiedByUserId);
        Assert.Equal(fixture.Clock.GetUtcNow(), found.Input.BirthDate.VerifiedAtUtc);
        Assert.Null(found.Input.BirthDate.Month); Assert.Null(found.Input.BirthDate.Day);
        var record = new SaveDeceased(Guid.NewGuid(), Guid.NewGuid(), 0, new(person.PersonId, person.Input.NameRaw, new HistoricalDate { RawText = "旧暦八月頃" }, RecordedAgeLabel: "行年", RecordedAgeText: "八十八", DharmaNameRaw: "釋\U000E0100架空"))
        {
            Households = [new(Guid.NewGuid(), home1, "本家"), new(Guid.NewGuid(), home2, "縁家")]
        };
        var deceasedSaved = await Deceased.SaveAsync(record);
        var deceased = Assert.Single(await Deceased.SearchAsync("釋"));
        Assert.Equal(record.Input, deceased.Input); Assert.Equal(2, deceased.Households.Count);
        Assert.Single((await People.GetAsync(person.PersonId))!.Households);
        Assert.Equal(deceasedSaved, await Deceased.SaveAsync(record));
        Assert.Equal("DECEASED_ALREADY_EXISTS", (await Assert.ThrowsAsync<UseCaseException>(() => Deceased.SaveAsync(record with { OperationId = Guid.NewGuid(), DeceasedId = Guid.NewGuid() }).AsTask())).Code);
    }

    [Fact, Trait("Acceptance", "T-LED-10"), Trait("Acceptance", "T-AUTH-01"), Trait("Acceptance", "T-ARC-03")]
    public async Task RelationFailureRollsBackChangesAndRemovalRequiresAdministratorAndRetainsAudit()
    {
        await fixture.SignInAsync();
        var id = Guid.NewGuid(); var alias = new SearchAliasInput(Guid.NewGuid(), AliasKind.SearchAlias, "旧記録");
        var create = new SavePerson(Guid.NewGuid(), id, 0, new("元の氏名")) { Aliases = [alias] };
        await People.SaveAsync(create);
        var invalid = create with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Input = new("保存されない氏名"), Households = [new(Guid.NewGuid(), Guid.NewGuid())] };
        Assert.Equal("REFERENCE_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(invalid).AsTask())).Code);
        Assert.Equal(create.Input, (await People.GetAsync(id))!.Input);
        await fixture.SignInAsync("editor");
        var remove = create with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Aliases = [] };
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(remove).AsTask())).Code);
        Assert.Single((await People.GetAsync(id))!.Aliases);
        await fixture.SignInAsync();
        using (Application.Storage.AutoSaveScope.Enter())
            Assert.Equal("CONFIRMATION_REQUIRED", (await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(remove).AsTask())).Code);
        var updated = await People.SaveAsync(remove);
        Assert.Equal(2, updated.Revision);
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(remove with { OperationId = Guid.NewGuid() }).AsTask())).Code);
        var deleted = await People.SetDeletedAsync(new(Guid.NewGuid(), id, updated.Revision, true));
        Assert.Null(await People.GetAsync(id));
        Assert.Single(await People.SearchAsync(deleted: true));
        await People.SetDeletedAsync(new(Guid.NewGuid(), id, deleted.Revision, false));
        Assert.Empty((await People.GetAsync(id))!.Aliases);
        using var db = fixture.Database.OpenContext();
        Assert.True(db.Set<PersonSearchAlias>().Single().IsDeleted);
        Assert.Equal(4, db.Set<OperationReceipt>().Count());
        Assert.Equal(4, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
        Assert.Contains(db.Set<AuditEvent>(), row => row.Action == "RemoveRelation" && row.EntityId == alias.Id && row.OperationId == remove.OperationId);
    }

    [Fact]
    public async Task APersonCannotBeDeletedUntilEveryKinshipIsRemoved()
    {
        await fixture.SignInAsync();
        var parent = new Person { Id = Guid.NewGuid(), NameRaw = "架空親" };
        var child = new Person { Id = Guid.NewGuid(), NameRaw = "架空子" };
        var link = new KinshipLink { Id = Guid.NewGuid(), FirstPersonId = parent.Id, SecondPersonId = child.Id };
        using var db = fixture.Database.OpenContext();
        db.AddRange(parent, child, link);
        await db.SaveChangesAsync();
        foreach (var id in new[] { parent.Id, child.Id })
            Assert.Equal("HAS_DEPENDENCIES", (await Assert.ThrowsAsync<UseCaseException>(() =>
                People.SetDeletedAsync(new(Guid.NewGuid(), id, 1, true)).AsTask())).Code);
        link.IsDeleted = true;
        link.DeletedAtUtc = fixture.Clock.GetUtcNow();
        link.DeletedByUserId = fixture.AdministratorId;
        link.DeleteReason = "続柄の解除";
        await db.SaveChangesAsync();
        await People.SetDeletedAsync(new(Guid.NewGuid(), child.Id, 1, true));
        Assert.Null(await People.GetAsync(child.Id));
    }

    [Fact, Trait("Acceptance", "T-LED-03")]
    public async Task ReadingVariantsAreDistinctAliasesAndReadingWithoutDharmaNameIsRejected()
    {
        await fixture.SignInAsync();
        var person = new SavePerson(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空人物"))
        {
            Aliases = [new(Guid.NewGuid(), AliasKind.SearchAlias, "角田", "つのだ"), new(Guid.NewGuid(), AliasKind.SearchAlias, "角田", "すみだ")]
        };
        await People.SaveAsync(person);
        Assert.Equal(person.PersonId, Assert.Single(await People.SearchAsync("つのだ")).Id);
        Assert.Equal(person.PersonId, Assert.Single(await People.SearchAsync("すみだ")).Id);
        var record = new SaveDeceased(Guid.NewGuid(), Guid.NewGuid(), 0, new(person.PersonId, "架空人物", new HistoricalDate(), DharmaReadingRaw: "しゃか"));
        Assert.Equal("VALIDATION_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => Deceased.SaveAsync(record).AsTask())).Code);
        using var db = fixture.Database.OpenContext();
        Assert.Empty(db.Set<DeceasedRecord>()); Assert.Empty(db.Set<DharmaNameRecord>());
        Assert.Single(db.Set<OperationReceipt>());
    }

    public void Dispose() => fixture.Dispose();
}
