using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class HouseholdServiceTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private HouseholdService Service => new(fixture.Transactions, fixture.Session, fixture.Clock);

    [Fact, Trait("Acceptance", "T-LED-01")]
    public async Task OneSaveRegistersTheWholeFamilyOnceWithTheFirstMemberAsRepresentative()
    {
        await fixture.SignInAsync("editor");
        var command = new RegisterHouseholdBundle(Guid.NewGuid(), Guid.NewGuid(), new("架空家"),
            new(new("架空　花子", "かくうはなこ"), "本人") { LivingName = new("釋妙光", "しゃくみょうこう") },
            [new(new("架空　太郎"), "子") { LivingName = new("釋慈光") }]);
        var result = await Service.RegisterAsync(command);
        Assert.Equal(result, await Service.RegisterAsync(command));
        using var db = fixture.Database.OpenContext();
        var household = Assert.Single(db.Set<Household>());
        Assert.Equal(command.HouseholdId, household.Id);
        var home = Assert.Single(await Service.ListAsync("カクウハナコ"));
        Assert.Equal("かくうはなこ", home.RepresentativeReading);
        Assert.Matches("^H-[2-9A-HJKMNP-Z]{6}$", home.HouseholdCode);
        var members = db.Set<PersonHouseholdLink>().Join(db.Set<Person>(), l => l.PersonId, p => p.Id,
            (l, p) => new { l.HouseholdId, l.RelationshipRaw, p.Id, p.NameRaw, p.ReadingRaw }).ToArray();
        Assert.Equal(2, members.Length);
        Assert.All(members, row => Assert.Equal(household.Id, row.HouseholdId));
        var representative = Assert.Single(members, row => row.Id == household.RepresentativePersonId);
        Assert.Equal(("架空　花子", "かくうはなこ", "本人"), (representative.NameRaw, representative.ReadingRaw, representative.RelationshipRaw));
        Assert.Contains(members, row => row.NameRaw == "架空　太郎" && row.RelationshipRaw == "子");
        Assert.Single(db.Set<OperationReceipt>());
        var people = await new PersonService(fixture.Transactions, fixture.Session, fixture.Clock).ListAsync(householdId: household.Id);
        Assert.Equal("釋妙光", people.Single(p => p.Id == representative.Id).DharmaNameRaw);
        Assert.Equal("しゃくみょうこう", people.Single(p => p.Id == representative.Id).DharmaReadingRaw);
        Assert.Equal("釋慈光", people.Single(p => p.Id != representative.Id).DharmaNameRaw);
        Assert.Equal(7, db.Set<AuditEvent>().Count());
        Assert.Equal(1, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
    }

    [Fact]
    public async Task GlobalSearchUsesCurrentPermissionsAndReturnsBoundedLinkedCandidatesWithOriginalGlyphs()
    {
        await fixture.SignInAsync("editor");
        var id = Guid.NewGuid();
        await Service.RegisterAsync(new(Guid.NewGuid(), id, new("架空家", PhoneRaw: "０３－１２３４－５６７８"),
            new(new("髙橋　花子")), [new(new("髙橋　太郎"))]));
        var search = new SearchDirectoryHandler(fixture.Transactions, fixture.Session);
        await fixture.SignInAsync("viewer");
        var found = await search.HandleAsync(new("高橋 花子"), default);
        Assert.Equal("髙橋　花子", Assert.Single(found.People).NameRaw);
        Assert.Equal(id, Assert.Single(found.Households).Id);
        Assert.Equal(id, Assert.Single((await search.HandleAsync(new("0312345678"), default)).Households).Id);
        Assert.Empty((await search.HandleAsync(new(" － -"), default)).People);
        fixture.Session.Lock();
        await Assert.ThrowsAsync<UseCaseException>(() => search.HandleAsync(new("高橋"), default).AsTask());
    }

    [Fact]
    public async Task InvalidFamilyMemberDoesNotLeaveAnEmptyHouseholdOrConsumeTheOperation()
    {
        await fixture.SignInAsync("editor");
        var command = new RegisterHouseholdBundle(Guid.NewGuid(), Guid.NewGuid(), new("架空家"),
            new(new("架空　甲")), [new(new("　"))]);
        await Assert.ThrowsAsync<UseCaseException>(() => Service.RegisterAsync(command).AsTask());
        var invalid = command with { Family = [new(new("架空　乙")) { LivingName = new("", "読みのみ") }] };
        Assert.Equal("VALIDATION_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => Service.RegisterAsync(invalid).AsTask())).Code);
        using var db = fixture.Database.OpenContext();
        Assert.Empty(db.Set<Household>());
        Assert.Empty(db.Set<Person>());
        Assert.Empty(db.Set<OperationReceipt>());
        await Service.RegisterAsync(command with { Family = [] });
    }

    [Fact, Trait("Acceptance", "T-LED-01"), Trait("Acceptance", "T-LED-03"), Trait("Acceptance", "T-ARC-03")]
    public async Task SaveSearchAndUpdatePreserveRawUnicodeAndRejectStaleRevisions()
    {
        await fixture.SignInAsync("editor");
        var service = Service;
        var original = new HouseholdInput("  辻\U000E0100家𠮷  ", HouseholdCode: "H-123", AddressRaw: "一丁目\r\n二番", NoteRaw: "=記録");
        var create = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, original);
        var saved = await service.SaveAsync(create);
        Assert.Equal(1, saved.Revision);
        var found = Assert.Single(await service.SearchAsync("辻"));
        Assert.Equal(original, found.Input);
        var edit = create with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Input = original with { PhoneRaw = "00-0000-0000" } };
        var updated = await service.SaveAsync(edit);
        Assert.Equal(2, updated.Revision);
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveAsync(edit with { OperationId = Guid.NewGuid() }).AsTask())).Code);
        // A retry returns the original result even after a later successful edit.
        Assert.Equal(saved, await service.SaveAsync(create));
        Assert.Equal(updated.Revision, (await service.GetAsync(create.HouseholdId))!.Revision);
        using var db = fixture.Database.OpenContext();
        Assert.Equal(2, db.Set<AuditEvent>().Count());
        Assert.Equal(2, db.Set<OperationReceipt>().Count());
        Assert.Equal(2, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
        Assert.All(db.Set<AuditEvent>(), audit => Assert.Equal(fixture.EditorId, audit.ActorUserId));
    }

    [Fact]
    public async Task DistrictAndCategoryApplyTogetherBeforeLimitingActiveAndDeletedHouseholds()
    {
        await fixture.SignInAsync();
        var district = Guid.NewGuid();
        var category = Guid.NewGuid();
        using (var db = fixture.Database.OpenContext())
        {
            db.AddRange(new BasicLookup { Id = district, Kind = LookupKind.District, Code = "N", LabelRaw = "北地区" },
                new BasicLookup { Id = category, Kind = LookupKind.HouseholdCategory, Code = "A", LabelRaw = "地区内" });
            await db.SaveChangesAsync();
        }
        var service = Service;
        var matching = new HouseholdInput("架空世帯C", DistrictId: district, CategoryId: category);
        await service.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, matching with { DisplayNameRaw = "架空世帯A", DistrictId = null }));
        await service.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, matching with { DisplayNameRaw = "架空世帯B", CategoryId = null }));
        var saved = await service.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, matching));
        Assert.Equal(saved.HouseholdId, Assert.Single(await service.ListAsync("架空世帯", district, category, take: 1)).Id);
        await service.SetDeletedAsync(new(Guid.NewGuid(), saved.HouseholdId, saved.Revision, true));
        Assert.Empty(await service.ListAsync("架空世帯", district, category));
        Assert.Equal(saved.HouseholdId, Assert.Single(await service.SearchAsync("架空世帯", district, category, deleted: true)).Id);
    }

    [Fact]
    public async Task AnnualFeeGraveAndCountAreValidatedAndGeneratedNumbersRetryCollisions()
    {
        await fixture.SignInAsync();
        var request = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0,
            new("甲家", HouseholdCode: "", MaintenanceFeeYen: 12345, GraveStatus: GraveStatus.HasGrave, BuddhaCountOverride: 4));
        await Service.SaveAsync(request);
        var first = (await Service.GetAsync(request.HouseholdId))!;
        Assert.StartsWith("H-", first.Input.HouseholdCode);
        Assert.Equal(12345, first.Input.MaintenanceFeeYen);
        Assert.Equal(GraveStatus.HasGrave, first.Input.GraveStatus);
        Assert.Equal(4, first.EffectiveBuddhaCount);
        var second = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("乙家", HouseholdCode: first.Input.HouseholdCode), true);
        await Service.SaveAsync(second);
        var row = Assert.Single(await Service.ListAsync("乙家"));
        Assert.NotEqual(first.Input.HouseholdCode, row.HouseholdCode);
        foreach (var input in new[]
        {
            first.Input with { BuddhaCountOverride = -1 }, first.Input with { BuddhaCountOverride = 10000 },
            first.Input with { MaintenanceFeeYen = -1 }, first.Input with { MaintenanceFeeYen = 100_000_000 },
            first.Input with { GraveStatus = (GraveStatus)9 }
        })
            Assert.Equal("VALIDATION_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() =>
                Service.SaveAsync(new(Guid.NewGuid(), first.Id, first.Revision, input)).AsTask())).Code);
    }

    [Fact]
    public async Task HouseholdCodesPreserveTheOriginalAndReserveTheNormalizedNumberEvenAfterDeletion()
    {
        await fixture.SignInAsync();
        var service = Service;
        var first = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯", HouseholdCode: "Ａ-０１"));
        await service.SaveAsync(first);
        Assert.Equal("Ａ-０１", Assert.Single(await service.ListAsync("a-01")).HouseholdCode);
        await service.SetDeletedAsync(new(Guid.NewGuid(), first.HouseholdId, 1, true));
        var duplicate = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("別の架空世帯", HouseholdCode: "a-01"));
        Assert.Equal("HOUSEHOLD_CODE_DUPLICATE",
            (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveAsync(duplicate).AsTask())).Code);
        Assert.Equal(first.Input, (await service.GetAsync(first.HouseholdId, deleted: true))!.Input);
    }

    [Fact, Trait("Acceptance", "T-ARC-03")]
    public async Task ConcurrentRetriesCommitOneBusinessChangeAndRejectMismatchedRequestsOrActors()
    {
        await fixture.SignInAsync();
        var service = Service;
        var request = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯"));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 4).Select(_ => Task.Run(async () => { await start.Task; return await service.SaveAsync(request); })).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(tasks);
        Assert.All(results, result => Assert.Equal(results[0], result));
        Assert.Equal("OPERATION_MISMATCH", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveAsync(request with { Input = new("別の架空世帯") }).AsTask())).Code);
        await fixture.SignInAsync("editor");
        Assert.Equal("OPERATION_MISMATCH", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveAsync(request).AsTask())).Code);
        using var db = fixture.Database.OpenContext();
        Assert.Single(db.Set<Household>()); Assert.Single(db.Set<AuditEvent>()); Assert.Single(db.Set<OperationReceipt>());
        Assert.Equal(1, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
    }

    [Fact, Trait("Acceptance", "T-LED-01")]
    public async Task NoOpUpdateStillReturnsTheActualCommittedRevision()
    {
        await fixture.SignInAsync();
        var service = Service;
        var create = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯"));
        await service.SaveAsync(create);
        var update = await service.SaveAsync(create with { OperationId = Guid.NewGuid(), ExpectedRevision = 1 });
        Assert.Equal(2, update.Revision);
        Assert.Equal(update.Revision, (await service.GetAsync(create.HouseholdId))!.Revision);
    }

    [Fact, Trait("Acceptance", "T-LED-01"), Trait("Acceptance", "T-LED-10")]
    public async Task RepresentativeLinkIsSavedAtomicallyAndPreventsUnconditionalDeletion()
    {
        await fixture.SignInAsync();
        var personId = Guid.NewGuid();
        using (var db = fixture.Database.OpenContext())
        {
            db.Add(new Person { Id = personId, NameRaw = "架空代表者", SearchKey = "架空代表者" });
            db.SaveChanges();
        }
        var service = Service;
        var create = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯", RepresentativePersonId: personId));
        await service.SaveAsync(create);
        Assert.Equal("架空代表者", Assert.Single(await service.SearchAsync()).RepresentativeName);
        using (var db = fixture.Database.OpenContext())
        {
            Assert.Equal(personId, db.Set<Household>().Single().RepresentativePersonId);
            Assert.Equal(personId, db.Set<PersonHouseholdLink>().Single().PersonId);
            Assert.Equal(2, db.Set<AuditEvent>().Count());
            Assert.Equal(1, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
        }
        Assert.Equal("HAS_DEPENDENCIES", (await Assert.ThrowsAsync<UseCaseException>(() => service.SetDeletedAsync(new(Guid.NewGuid(), create.HouseholdId, 1, true)).AsTask())).Code);
        Assert.Equal("REFERENCE_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯", DistrictId: Guid.NewGuid()))).AsTask())).Code);
    }

    [Fact, Trait("Acceptance", "T-LED-10"), Trait("Acceptance", "T-AUTH-01")]
    public async Task AdministratorCanDeleteAndRestoreAnIndependentHouseholdAndViewerCannotWrite()
    {
        await fixture.SignInAsync();
        var service = Service;
        var id = Guid.NewGuid();
        await service.SaveAsync(new(Guid.NewGuid(), id, 0, new("架空世帯")));
        await fixture.SignInAsync("editor");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SetDeletedAsync(new(Guid.NewGuid(), id, 1, true)).AsTask())).Code);
        await fixture.SignInAsync();
        var deleted = await service.SetDeletedAsync(new(Guid.NewGuid(), id, 1, true));
        Assert.Null(await service.GetAsync(id)); Assert.Empty(await service.SearchAsync());
        Assert.Null(Assert.Single(await service.SearchAsync(deleted: true)).DeleteReason);
        var restored = await service.SetDeletedAsync(new(Guid.NewGuid(), id, deleted.Revision, false));
        Assert.Equal(3, restored.Revision); Assert.False((await service.GetAsync(id))!.IsDeleted);
        await fixture.SignInAsync("viewer");
        Assert.Single(await service.SearchAsync());
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new("拒否される入力"))).AsTask())).Code);
        await Assert.ThrowsAsync<UseCaseException>(() => service.SearchAsync(deleted: true).AsTask());
    }

    [Fact, Trait("Acceptance", "T-ARC-03")]
    public async Task AuditFailureRollsBackBusinessReceiptAndSequenceAndTheRequestCanBeRetried()
    {
        await fixture.SignInAsync();
        using (var db = fixture.Database.OpenContext())
            db.Database.ExecuteSqlRaw("CREATE TRIGGER FixtureAuditFailure BEFORE INSERT ON AuditEvent BEGIN SELECT RAISE(ABORT, 'fixture audit failure'); END;");
        var service = Service;
        var request = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯"));
        Assert.Equal("CONSTRAINT_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveAsync(request).AsTask())).Code);
        using (var db = fixture.Database.OpenContext())
        {
            Assert.Empty(db.Set<Household>()); Assert.Empty(db.Set<OperationReceipt>()); Assert.Empty(db.Set<AuditEvent>());
            Assert.Equal(0, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
            db.Database.ExecuteSqlRaw("DROP TRIGGER FixtureAuditFailure;");
        }
        Assert.Equal(1, (await service.SaveAsync(request)).Revision);
    }

    [Fact, Trait("Acceptance", "T-LED-03")]
    public async Task InvalidUtf16IsRejectedBeforeJsonCanReplaceTheOriginalText()
    {
        await fixture.SignInAsync();
        await Assert.ThrowsAsync<UseCaseException>(() => Service.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯", NoteRaw: "\ud800"))).AsTask());
        using var db = fixture.Database.OpenContext();
        Assert.Empty(db.Set<Household>()); Assert.Empty(db.Set<OperationReceipt>());
    }

    public void Dispose() => fixture.Dispose();
}
