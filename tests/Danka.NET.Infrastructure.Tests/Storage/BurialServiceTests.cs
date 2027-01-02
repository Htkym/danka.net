using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Settings;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class BurialServiceTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private BurialService Service => new(fixture.Transactions, fixture.Session, fixture.Clock);

    [Fact]
    public async Task MergedChangesKeepTheLastVerificationStateAndOriginalCode()
    {
        await fixture.SignInAsync();
        var site = Guid.NewGuid();
        await Service.SaveSiteAsync(new(Guid.NewGuid(), site, 0, new("確認用墓地", BurialSiteKind.Cemetery)));
        var root = Assert.Single(await Service.LocationsAsync(site));
        var space = Guid.NewGuid();
        var input = new BurialSpaceInput(site, root.Id, "甲", BurialSpaceKind.GravePlot);
        await Service.SaveSpaceAsync(new(Guid.NewGuid(), space, 0, input));
        using (AutoSaveScope.Enter())
        {
            await Service.SaveSpaceAsync(new(Guid.NewGuid(), space, 1,
                input with { CodeRaw = "乙", CheckStatus = VerificationStatus.Confirmed, CheckReasonRaw = "現地" }));
            await Service.SaveSpaceAsync(new(Guid.NewGuid(), space, 2, input with { CodeRaw = "丙" }));
        }
        using var db = fixture.Database.OpenContext();
        var audit = db.Set<AuditEvent>().Single(e => e.EntityId == space && e.Action == "Update");
        using var json = System.Text.Json.JsonDocument.Parse(audit.BeforeAfterJson);
        var changes = json.RootElement.GetProperty("changes");
        Assert.Equal("甲", changes.GetProperty("before").GetProperty("CodeRaw").GetString());
        Assert.Equal("丙", changes.GetProperty("after").GetProperty("CodeRaw").GetString());
        Assert.Null(changes.GetProperty("CheckedByUserId").GetString());
        Assert.Null(changes.GetProperty("CheckedAtUtc").GetString());
    }

    [Fact, Trait("Acceptance", "T-BUR-08"), Trait("Acceptance", "T-LED-02")]
    public async Task NameSearchFollowsCurrentRightsAndIntermentsWithoutReturningVoidedRelations()
    {
        await fixture.SignInAsync();
        var service = Service; var site = Guid.NewGuid();
        await service.SaveSiteAsync(new(Guid.NewGuid(), site, 0, new("検索試験墓地", BurialSiteKind.Cemetery)));
        var location = Assert.Single(await service.LocationsAsync(site));
        var space = Guid.NewGuid();
        await service.SaveSpaceAsync(new(Guid.NewGuid(), space, 0, new(site, location.Id, "A-01", BurialSpaceKind.GravePlot)));
        var household = new Household { Id = Guid.NewGuid(), DisplayNameRaw = "架空世帯甲", SearchKey = SearchText.Normalize("架空世帯甲") };
        var holder = new Person { Id = Guid.NewGuid(), NameRaw = "架空保持者", SearchKey = SearchText.Normalize("架空保持者") };
        var related = new Person { Id = Guid.NewGuid(), NameRaw = "架空関係者", SearchKey = SearchText.Normalize("架空関係者") };
        var old = new Person { Id = Guid.NewGuid(), NameRaw = "取消済み保持者", SearchKey = SearchText.Normalize("取消済み保持者") };
        var person = new Person { Id = Guid.NewGuid(), NameRaw = "架空故人本人", SearchKey = SearchText.Normalize("架空故人本人") };
        var deceased = new DeceasedRecord { Id = Guid.NewGuid(), PersonId = person.Id, SecularNameRaw = "架空過去帳名", SecularSearchKey = SearchText.Normalize("架空過去帳名") };
        using (var db = fixture.Database.OpenContext())
        {
            db.AddRange(household, holder, related, old, person, deceased,
                new PersonSearchAlias { Id = Guid.NewGuid(), PersonId = holder.Id, TextRaw = "旧字体別名", ReadingRaw = "きゅうじたいべつめい",
                    SearchKey = SearchText.Normalize("旧字体別名") + "\n" + SearchText.Normalize("きゅうじたいべつめい") },
                new DharmaNameRecord { Id = Guid.NewGuid(), PersonId = person.Id, NameRaw = "架空法名", SearchKey = SearchText.Normalize("架空法名") },
                new DeceasedPersonLink { Id = Guid.NewGuid(), DeceasedRecordId = deceased.Id, RelatedPersonId = related.Id },
                new BurialRight { Id = Guid.NewGuid(), BurialSpaceId = space, HouseholdId = household.Id, HolderPersonId = holder.Id },
                new BurialRight { Id = Guid.NewGuid(), BurialSpaceId = space, HolderPersonId = old.Id, Status = CurrentRecordStatus.Voided },
                new IntermentRecord { Id = Guid.NewGuid(), BurialSpaceId = space, DeceasedRecordId = deceased.Id });
            await db.SaveChangesAsync();
        }
        foreach (var name in new[] { "a-01", "架空世帯甲", "架空保持者", "旧字体別名", "架空過去帳名", "架空法名", "架空関係者" })
            Assert.Equal(space, Assert.Single(await service.SearchAsync(search: name)).Id);
        Assert.Empty(await service.SearchAsync(search: "取消済み保持者"));
        Assert.Equal(space, Assert.Single(await service.ListAsync(site, location.Id, "旧字体別名", householdId: household.Id, take: 1)).Id);
        Assert.Empty(await service.SearchAsync(site, Guid.NewGuid(), "旧字体別名", householdId: household.Id));
        Assert.Empty(await service.ListAsync(Guid.NewGuid(), location.Id, "旧字体別名", householdId: household.Id));
        Assert.Equal("架空世帯甲 ・ 架空保持者", Assert.Single(await service.ListAsync(search: "旧 字体別名")).CurrentHolders);
        Assert.Equal("A-01", Assert.Single(await service.ListAsync(search: "０１")).Input.CodeRaw);
        Assert.Empty(await service.ListAsync(search: "取消済み保持者"));
        Assert.Empty(await service.ListAsync(search: "甲\" OR 乙"));
        var homes = new Danka.NET.Application.Ledger.HouseholdService(fixture.Transactions, fixture.Session);
        Assert.Equal(household.Id, Assert.Single(await homes.ListAsync("架空 世帯")).Id);
        var people = new Danka.NET.Application.Ledger.PersonService(fixture.Transactions, fixture.Session);
        var alias = Assert.Single(await people.ListAsync("旧字体"));
        Assert.Equal("旧字体別名", alias.Aliases);
        Assert.Equal("きゅうじたいべつめい", alias.AliasReadings);
        var register = new Danka.NET.Application.Ledger.DeceasedService(fixture.Transactions, fixture.Session);
        Assert.Equal(deceased.Id, Assert.Single(await register.ListAsync("架空法名")).Id);

        using (var db = fixture.Database.OpenContext())
        {
            SoftDeletableEntity[] rows = [db.Set<Household>().Single(row => row.Id == household.Id),
                db.Set<Person>().Single(row => row.Id == holder.Id), db.Set<DeceasedRecord>().Single(row => row.Id == deceased.Id)];
            foreach (var row in rows)
            {
                row.IsDeleted = true;
                row.DeletedAtUtc = fixture.Clock.GetUtcNow();
                row.DeletedByUserId = fixture.AdministratorId;
                row.DeleteReason = "非表示の確認";
            }
            await db.SaveChangesAsync();
        }
        foreach (var name in new[] { "架空世帯甲", "旧字体別名", "架空過去帳名", "架空法名", "架空関係者" })
            Assert.Empty(await service.ListAsync(search: name));
        Assert.Equal("削除済み世帯 ・ 削除済み人物", Assert.Single(await service.ListAsync(search: "a-01")).CurrentHolders);
    }

    [Fact]
    public async Task CatalogKeepsAllSiteChoicesAndOnlyTheSelectedTreeAndMatchingPlots()
    {
        await fixture.SignInAsync();
        var service = Service;
        Assert.Empty((await service.CatalogAsync()).Sites);
        var east = Guid.NewGuid();
        var west = Guid.NewGuid();
        await service.SaveSiteAsync(new(Guid.NewGuid(), west, 0, new("B棟", BurialSiteKind.Columbarium)));
        await service.SaveSiteAsync(new(Guid.NewGuid(), east, 0, new("A棟", BurialSiteKind.Columbarium, "正面")));
        var root = Assert.Single(await service.LocationsAsync(west));
        var floor = Guid.NewGuid();
        await service.SaveLocationAsync(new(Guid.NewGuid(), floor, 0, new(west, root.Id, LocationKind.Floor, "二階", "２", 12)));
        var slot = new BurialSpaceInput(west, floor, "東-０１", BurialSpaceKind.ColumbariumSlot, NoteRaw: "二列目");
        var id = Guid.NewGuid();
        await service.SaveSpaceAsync(new(Guid.NewGuid(), id, 0, slot));
        var initial = await service.CatalogAsync();
        var settings = new DirectorySettingsService(fixture.Transactions, fixture.Session, fixture.Clock);
        Assert.Equal((await settings.GetAsync()).ContentChangeSequence, initial.ContentChangeSequence);
        Assert.Equal([east, west], initial.Sites.Select(row => row.Id));
        Assert.Equal("正面", initial.Sites[0].Input.NoteRaw);
        Assert.Equal(root.Id, initial.Sites[1].RootNodeId);
        Assert.Equal(east, Assert.Single(initial.Locations).BurialSiteId);
        Assert.Empty(initial.Spaces);
        var selected = await service.CatalogAsync(west, "東 01");
        Assert.Equal(await service.SitesAsync(), selected.Sites);
        Assert.Equal(await service.LocationsAsync(west), selected.Locations);
        Assert.Equal(slot, Assert.Single(selected.Spaces).Input);
        await service.SetDeletedAsync(new(Guid.NewGuid(), id, 1, true));
        var afterDeletion = await service.CatalogAsync(west);
        Assert.Empty(afterDeletion.Spaces);
        Assert.True(afterDeletion.ContentChangeSequence > selected.ContentChangeSequence);
        Assert.True(Assert.Single((await service.CatalogAsync(west, "０１", deleted: true)).Spaces).IsDeleted);
        await fixture.SignInAsync("viewer");
        await Assert.ThrowsAsync<UseCaseException>(() => service.CatalogAsync(west, deleted: true).AsTask());
    }

    [Fact, Trait("Acceptance", "T-BUR-01"), Trait("Acceptance", "T-BUR-02")]
    public async Task LocationTreeAndNumberScopeAllowMovingSpacesButRejectMovingNodesAndDuplicateCodes()
    {
        await fixture.SignInAsync();
        var service = Service; var siteId = Guid.NewGuid();
        var create = new SaveBurialSite(Guid.NewGuid(), siteId, 0, new("架空納骨堂", BurialSiteKind.Columbarium));
        Assert.Equal(await service.SaveSiteAsync(create), await service.SaveSiteAsync(create));
        var root = Assert.Single(await service.LocationsAsync(siteId));
        Assert.Equal(LocationKind.Root, root.Kind);
        var floor1 = new SaveLocation(Guid.NewGuid(), Guid.NewGuid(), 0, new(siteId, root.Id, LocationKind.Floor, "一階"));
        var floor2 = floor1 with { OperationId = Guid.NewGuid(), LocationId = Guid.NewGuid(), Input = floor1.Input with { NameRaw = "二階" } };
        await service.SaveLocationAsync(floor1); await service.SaveLocationAsync(floor2);
        Assert.Equal("LOCATION_MOVE_UNSUPPORTED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveLocationAsync(floor1 with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Input = floor1.Input with { ParentId = floor2.LocationId } }).AsTask())).Code);
        var space = new SaveBurialSpace(Guid.NewGuid(), Guid.NewGuid(), 0, new(siteId, floor1.LocationId, " Ａ-０１ ", BurialSpaceKind.ColumbariumSlot));
        await service.SaveSpaceAsync(space);
        Assert.Equal(space.Input, Assert.Single(await service.SearchAsync(search: "a-01")).Input);
        var duplicate = space with { OperationId = Guid.NewGuid(), SpaceId = Guid.NewGuid(), Input = space.Input with { CodeRaw = "A-01" } };
        Assert.Equal("CONSTRAINT_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveSpaceAsync(duplicate).AsTask())).Code);
        await service.SaveSpaceAsync(duplicate with { OperationId = Guid.NewGuid(), SpaceId = Guid.NewGuid(), Input = duplicate.Input with { NumberingScopeNodeId = floor2.LocationId } });
        var deleted = await service.SetDeletedAsync(new(Guid.NewGuid(), space.SpaceId, 1, true));
        Assert.Equal("CONSTRAINT_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveSpaceAsync(duplicate).AsTask())).Code);
        await service.SetDeletedAsync(new(Guid.NewGuid(), space.SpaceId, deleted.Revision, false));
        Assert.Equal(2, (await service.SearchAsync(search: "A-01")).Count);
        var move = space with { OperationId = Guid.NewGuid(), ExpectedRevision = 3, Input = space.Input with { NumberingScopeNodeId = floor2.LocationId } };
        Assert.Equal("SPACE_CODE_EXISTS", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveSpaceAsync(move).AsTask())).Code);
        await service.SaveSpaceAsync(move with { Input = move.Input with { CodeRaw = "A-02" } });
        Assert.Empty(await service.ListAsync(locationId: floor1.LocationId));
        Assert.Equal(2, (await service.ListAsync(locationId: floor2.LocationId)).Count);
    }

    [Fact, Trait("Acceptance", "T-BUR-03"), Trait("Acceptance", "T-BUR-05"), Trait("Acceptance", "T-BUR-06"), Trait("Acceptance", "T-BUR-07")]
    public async Task BaselinesCorrectionsAndVacancyStaySeparateAndSecondCurrentIntermentIsRejected()
    {
        await fixture.SignInAsync();
        var service = Service; var site = Guid.NewGuid();
        await service.SaveSiteAsync(new(Guid.NewGuid(), site, 0, new("架空墓地", BurialSiteKind.Cemetery)));
        var location = Assert.Single(await service.LocationsAsync(site));
        var space1 = new SaveBurialSpace(Guid.NewGuid(), Guid.NewGuid(), 0, new(site, location.Id, "1", BurialSpaceKind.GravePlot));
        var space2 = space1 with { OperationId = Guid.NewGuid(), SpaceId = Guid.NewGuid(), Input = space1.Input with { CodeRaw = "2", UsageStatus = UsageStatus.Vacant } };
        await service.SaveSpaceAsync(space1); await service.SaveSpaceAsync(space2);
        var person = Guid.NewGuid(); var deceased = Guid.NewGuid();
        await new PersonService(fixture.Transactions, fixture.Session).SaveAsync(new(Guid.NewGuid(), person, 0, new("架空人物")));
        await new DeceasedService(fixture.Transactions, fixture.Session).SaveAsync(new(Guid.NewGuid(), deceased, 0, new(person, "架空人物", new HistoricalDate { RawText = "不詳" })));
        var interment = new RecordInterment(Guid.NewGuid(), Guid.NewGuid(), new(deceased, space1.SpaceId, new HistoricalDate { RawText = "戦前頃" }));
        var saved = await service.RecordIntermentAsync(interment);
        Assert.Equal(saved, await service.RecordIntermentAsync(interment));
        Assert.Equal("SPACE_VACANT", (await Assert.ThrowsAsync<UseCaseException>(() => service.RecordIntermentAsync(interment with { OperationId = Guid.NewGuid(), RecordId = Guid.NewGuid(), Input = interment.Input with { BurialSpaceId = space2.SpaceId } }).AsTask())).Code);
        await service.SaveSpaceAsync(space2 with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Input = space2.Input with { UsageStatus = UsageStatus.Unknown } });
        Assert.Equal("INTERMENT_ALREADY_EXISTS", (await Assert.ThrowsAsync<UseCaseException>(() => service.RecordIntermentAsync(interment with { OperationId = Guid.NewGuid(), RecordId = Guid.NewGuid(), Input = interment.Input with { BurialSpaceId = space2.SpaceId } }).AsTask())).Code);
        Assert.Equal("SPACE_OCCUPIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveSpaceAsync(space1 with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Input = space1.Input with { UsageStatus = UsageStatus.Vacant } }).AsTask())).Code);
        var correction = interment with { OperationId = Guid.NewGuid(), RecordId = Guid.NewGuid(), CorrectsRecordId = interment.RecordId, ExpectedCorrectedRevision = 1, Input = interment.Input with { IntermentDate = new HistoricalDate { RawText = "戦後頃" } } };
        var right = new RecordBurialRight(Guid.NewGuid(), Guid.NewGuid(), new(space1.SpaceId, HolderPersonId: person));
        await service.RecordRightAsync(right);
        await fixture.SignInAsync("editor");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.RecordIntermentAsync(correction).AsTask())).Code);
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.RecordRightAsync(right with { OperationId = Guid.NewGuid(), RecordId = Guid.NewGuid(), CorrectsRecordId = right.RecordId, ExpectedCorrectedRevision = 1 }).AsTask())).Code);
        await fixture.SignInAsync();
        await service.RecordIntermentAsync(correction);
        var details = Assert.Single(await service.SearchAsync(), value => value.Id == space1.SpaceId);
        Assert.Equal(UsageStatus.Unknown, details.Input.UsageStatus);
        Assert.Single(details.Rights); Assert.Equal(2, details.Interments.Count);
        Assert.Equal("戦前頃", details.Interments.Single(value => value.Status == CurrentRecordStatus.Voided).Input.IntermentDate!.RawText);
        Assert.Equal(correction.RecordId, details.Interments.Single(value => value.Status == CurrentRecordStatus.Current).Id);
        Assert.Equal("HAS_DEPENDENCIES", (await Assert.ThrowsAsync<UseCaseException>(() => service.SetDeletedAsync(new(Guid.NewGuid(), space1.SpaceId, 1, true)).AsTask())).Code);
    }

    [Fact, Trait("Acceptance", "T-BUR-05"), Trait("Acceptance", "T-BUR-06")]
    public async Task CorrectingOnlyNotesPreservesBothCopiesOfTheVerifiedDates()
    {
        await fixture.SignInAsync();
        var service = Service;
        var site = Guid.NewGuid();
        var space = Guid.NewGuid();
        var person = Guid.NewGuid();
        var deceased = Guid.NewGuid();
        await service.SaveSiteAsync(new(Guid.NewGuid(), site, 0, new("架空墓地", BurialSiteKind.Cemetery)));
        var location = Assert.Single(await service.LocationsAsync(site));
        await service.SaveSpaceAsync(new(Guid.NewGuid(), space, 0, new(site, location.Id, "A1", BurialSpaceKind.GravePlot)));
        await new PersonService(fixture.Transactions, fixture.Session).SaveAsync(new(Guid.NewGuid(), person, 0, new("架空人物")));
        await new DeceasedService(fixture.Transactions, fixture.Session).SaveAsync(new(Guid.NewGuid(), deceased, 0, new(person, "架空人物", new HistoricalDate { RawText = "不詳" })));
        var date = new HistoricalDate { RawText = "戦前頃", VerificationStatus = VerificationStatus.Confirmed };
        await service.RecordRightAsync(new(Guid.NewGuid(), Guid.NewGuid(), new(space, HolderPersonId: person, KnownSince: date)));
        await service.RecordIntermentAsync(new(Guid.NewGuid(), Guid.NewGuid(), new(deceased, space, date with { RawText = "戦後頃" })));
        var original = (await service.GetAsync(space))!;
        var right = Assert.Single(original.Rights);
        var burial = Assert.Single(original.Interments);

        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        await service.RecordIntermentAsync(new(Guid.NewGuid(), Guid.NewGuid(), burial.Input with { NoteRaw = "訂正後" }, burial.Id, burial.Revision, "備考の誤記"));
        await service.RecordRightAsync(new(Guid.NewGuid(), Guid.NewGuid(), right.Input with { ContactNoteRaw = "訂正後" }, right.Id, right.Revision, "連絡先の誤記"));

        var updated = (await service.GetAsync(space))!;
        Assert.Equal(2, updated.Interments.Count);
        Assert.All(updated.Interments, item => Assert.Equal(burial.Input.IntermentDate, item.Input.IntermentDate));
        Assert.Equal("訂正後", updated.Interments.Single(item => item.Status == CurrentRecordStatus.Current).Input.NoteRaw);
        Assert.Equal(2, updated.Rights.Count);
        Assert.All(updated.Rights, item => Assert.Equal(right.Input.KnownSince, item.Input.KnownSince));
        Assert.Equal("訂正後", updated.Rights.Single(item => item.Status == CurrentRecordStatus.Current).Input.ContactNoteRaw);
    }

    [Fact, Trait("Acceptance", "H02"), Trait("Acceptance", "H03")]
    public async Task SuccessionSplitReburialAndReturnKeepOperationalHistoryAndRequireValidCurrentRecords()
    {
        await fixture.SignInAsync();
        var service = Service;
        var site = Guid.NewGuid();
        await service.SaveSiteAsync(new(Guid.NewGuid(), site, 0, new("架空墓地", BurialSiteKind.Cemetery)));
        var root = Assert.Single(await service.LocationsAsync(site)).Id;
        var source = Guid.NewGuid();
        var split = Guid.NewGuid();
        var collective = Guid.NewGuid();
        await service.SaveSpaceAsync(new(Guid.NewGuid(), source, 0, new(site, root, "甲", BurialSpaceKind.GravePlot, UsageStatus.InUse)));
        await service.SaveSpaceAsync(new(Guid.NewGuid(), split, 0, new(site, root, "乙", BurialSpaceKind.ColumbariumSlot, UsageStatus.Vacant)));
        await service.SaveSpaceAsync(new(Guid.NewGuid(), collective, 0, new(site, root, "丙", BurialSpaceKind.CollectiveSpace, UsageStatus.InUse)));
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var deceased = Guid.NewGuid();
        var people = new PersonService(fixture.Transactions, fixture.Session);
        await people.SaveAsync(new(Guid.NewGuid(), first, 0, new("先代")));
        await people.SaveAsync(new(Guid.NewGuid(), second, 0, new("承継者")));
        var date = new HistoricalDate
        {
            RawText = "令和七年", GregorianYear = 2025, SourceCalendar = CalendarKind.JapaneseEra,
            GregorianBasis = GregorianBasis.HumanConfirmedConversion, BasisNoteRaw = "原記載", Precision = DatePrecision.Year,
            VerificationStatus = VerificationStatus.Confirmed
        };
        await new DeceasedService(fixture.Transactions, fixture.Session).SaveAsync(new(Guid.NewGuid(), deceased, 0, new(first, "先代", date)));
        var previous = await service.RecordRightAsync(new(Guid.NewGuid(), Guid.NewGuid(), new(source, HolderPersonId: first, KnownSince: date)));
        var original = await service.RecordIntermentAsync(new(Guid.NewGuid(), Guid.NewGuid(), new(deceased, source, date)));
        var since = date with { GregorianYear = 2026, RawText = "令和八年" };
        var succeed = new SucceedBurialRight(Guid.NewGuid(), Guid.NewGuid(), previous.Id, 1, new(source, HolderPersonId: second, KnownSince: since));
        await fixture.SignInAsync("viewer");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SucceedRightAsync(succeed).AsTask())).Code);
        await fixture.SignInAsync("editor");
        Assert.Equal("DATE_ORDER", (await Assert.ThrowsAsync<UseCaseException>(() => service.SucceedRightAsync(succeed with
        {
            Successor = succeed.Successor with { KnownSince = since with { GregorianYear = 2024 } }
        }).AsTask())).Code);
        var successor = await service.SucceedRightAsync(succeed);
        Assert.Equal(successor, await service.SucceedRightAsync(succeed));
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() => service.SucceedRightAsync(succeed with
        {
            OperationId = Guid.NewGuid(), RecordId = Guid.NewGuid()
        }).AsTask())).Code);
        var rights = (await service.GetAsync(source))!.Rights;
        var historical = Assert.Single(rights, r => r.Status == CurrentRecordStatus.Historical);
        var active = Assert.Single(rights, r => r.Status == CurrentRecordStatus.Current);
        Assert.Equal(previous.Id, active.PredecessorId);
        Assert.Equal(EntryKind.Succession, active.EntryKind);
        Assert.Equal(first, historical.Input.HolderPersonId);
        Assert.Equal(second, active.Input.HolderPersonId);
        Assert.Equal(historical.EndedOn, active.Input.KnownSince);
        Assert.Equal(fixture.EditorId, historical.EndedOn?.VerifiedByUserId);
        Assert.Equal(fixture.AdministratorId, historical.Input.KnownSince?.VerifiedByUserId);
        var relinquish = new RelinquishBurialRight(Guid.NewGuid(), Guid.NewGuid(), successor.Id, 1, 1, since, UsageStatus.UnderMaintenance);
        Assert.Equal("SPACE_OCCUPIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.RelinquishRightAsync(relinquish).AsTask())).Code);
        var placement = new TransferInterment(Guid.NewGuid(), Guid.NewGuid(), original.Id, 1, EntryKind.Split, new(split, 1, since));
        var fragment = await service.TransferIntermentAsync(placement);
        Assert.Equal(fragment, await service.TransferIntermentAsync(placement));
        Assert.Equal(UsageStatus.InUse, (await service.GetAsync(split))!.Input.UsageStatus);
        var move = new TransferInterment(Guid.NewGuid(), Guid.NewGuid(), original.Id, 1, EntryKind.Reburial, new(collective, 1, since));
        Assert.Equal("INTERMENT_ALREADY_EXISTS", (await Assert.ThrowsAsync<UseCaseException>(() =>
            service.TransferIntermentAsync(move with { Destination = new(split, 2, since) }).AsTask())).Code);
        Assert.Equal(2, (await service.HistoryAsync(deceased)).Count(item => item.Status == CurrentRecordStatus.Current));
        var merged = await service.TransferIntermentAsync(move);
        var history = await service.HistoryAsync(deceased);
        Assert.Equal(3, history.Count);
        Assert.Equal(CurrentRecordStatus.Historical, history.Single(item => item.Id == original.Id).Status);
        Assert.Equal(IntermentKind.Collective, history.Single(item => item.Id == merged.Id).IntermentKind);
        Assert.Equal(IntermentKind.Split, history.Single(item => item.Id == fragment.Id).IntermentKind);
        Assert.All(history.Where(item => item.Status == CurrentRecordStatus.Current), item => Assert.Equal(original.Id, item.PredecessorId));
        await service.RelinquishRightAsync(relinquish);
        var closed = (await service.GetAsync(source))!;
        Assert.Equal(UsageStatus.UnderMaintenance, closed.Input.UsageStatus);
        Assert.All(closed.Rights, entry => Assert.Equal(CurrentRecordStatus.Historical, entry.Status));
        Assert.Equal(successor.Id, closed.Rights.Single(entry => entry.EntryKind == EntryKind.Relinquished).PredecessorId);
        Assert.Equal("SPACE_MAINTENANCE", (await Assert.ThrowsAsync<UseCaseException>(() =>
            service.RecordRightAsync(new(Guid.NewGuid(), Guid.NewGuid(), new(source, HolderPersonId: first))).AsTask())).Code);
        await fixture.SignInAsync();
        await service.RecordIntermentAsync(new(Guid.NewGuid(), Guid.NewGuid(), new(deceased, split, since, "訂正済"), fragment.Id, 1, "記載誤り"));
        var corrected = Assert.Single(await service.HistoryAsync(deceased), item => item.EntryKind == EntryKind.Correction);
        Assert.Equal(fragment.Id, corrected.CorrectsRecordId);
        Assert.Null(corrected.PredecessorId);
        Assert.Equal(IntermentKind.Split, corrected.IntermentKind);
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() =>
            service.VoidIntermentAsync(new(Guid.NewGuid(), original.Id, 2)).AsTask())).Code);
    }

    [Fact]
    public async Task TabletSlotsMoveSwapAndReleaseAtomicallyWithoutAffectingInterment()
    {
        await fixture.SignInAsync();
        var service = Service;
        var hall = Guid.NewGuid();
        var graveyard = Guid.NewGuid();
        var create = new SaveBurialSite(Guid.NewGuid(), hall, 0, new("位牌堂", BurialSiteKind.MemorialHall), CreateMap: true);
        Assert.Equal(await service.SaveSiteAsync(create), await service.SaveSiteAsync(create));
        await service.SaveSiteAsync(new(Guid.NewGuid(), graveyard, 0, new("墓地", BurialSiteKind.Cemetery)));
        var root = Assert.Single(await service.LocationsAsync(hall)).Id;
        var graveRoot = Assert.Single(await service.LocationsAsync(graveyard)).Id;
        var grave = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var person = Guid.NewGuid();
        var deceased = Guid.NewGuid();
        var household = Guid.NewGuid();
        using (var db = fixture.Database.OpenContext())
        {
            var map = Assert.Single(db.Set<MapDocument>());
            Assert.Equal(hall, map.BurialSiteId);
            Assert.Equal(map.Id, Assert.Single(db.Set<MapRevision>()).MapDocumentId);
            db.AddRange(new Person { Id = person, NameRaw = "故人甲" },
                new DeceasedRecord { Id = deceased, PersonId = person, SecularNameRaw = "故人甲" },
                new DharmaNameRecord { Id = Guid.NewGuid(), PersonId = person, NameRaw = "甲法名", SearchKey = SearchText.Normalize("甲法名") },
                new Household { Id = household, DisplayNameRaw = "乙家", SearchKey = SearchText.Normalize("乙家") });
            await db.SaveChangesAsync();
        }
        await service.SaveSpaceAsync(new(Guid.NewGuid(), grave, 0, new(graveyard, graveRoot, "墓", BurialSpaceKind.GravePlot)));
        await service.RecordIntermentAsync(new(Guid.NewGuid(), Guid.NewGuid(), new(deceased, grave)));
        foreach (var (id, label) in new[] { (first, "上"), (second, "下") })
            await service.SaveSpaceAsync(new(Guid.NewGuid(), id, 0, new(hall, root, label, BurialSpaceKind.MemorialTabletSlot, UsageStatus.Vacant)));

        Assert.Equal(grave, Assert.Single(await service.ListAsync(take: 1, intermentOnly: true)).Id);
        var assign = new SaveMemorialTablet(Guid.NewGuid(), Guid.NewGuid(), 0, new(first, DeceasedRecordId: deceased));
        await fixture.SignInAsync("viewer");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveTabletAsync(assign).AsTask())).Code);
        await fixture.SignInAsync("editor");
        await Assert.ThrowsAsync<UseCaseException>(() => service.SaveTabletAsync(assign with { Input = new(first) }).AsTask());
        await Assert.ThrowsAsync<UseCaseException>(() => service.SaveTabletAsync(assign with { Input = new(grave, household) }).AsTask());
        var tablet = await service.SaveTabletAsync(assign);
        Assert.Equal(tablet, await service.SaveTabletAsync(assign));
        Assert.Equal("甲法名", Assert.Single(await service.ListAsync(hall, search: "甲法名")).CurrentHolders);
        Assert.Equal(UsageStatus.InUse, (await service.GetAsync(first))!.Input.UsageStatus);
        var moved = await service.SaveTabletAsync(assign with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = tablet.Revision,
            Input = assign.Input with { BurialSpaceId = second, InscriptionRaw = "甲位牌", NoteRaw = "内部備考" }
        });
        Assert.Equal(UsageStatus.Vacant, (await service.GetAsync(first))!.Input.UsageStatus);
        Assert.Equal(UsageStatus.InUse, (await service.GetAsync(second))!.Input.UsageStatus);
        var family = await service.SaveTabletAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new(first, household)));
        Assert.Equal("乙家", Assert.Single(await service.ListAsync(hall, search: "乙家")).CurrentHolders);
        var a = (await service.GetAsync(first))!;
        var b = (await service.GetAsync(second))!;
        var swap = new SwapMemorialTablets(Guid.NewGuid(), first, a.Revision, second, b.Revision);
        Assert.Equal(await service.SwapTabletsAsync(swap), await service.SwapTabletsAsync(swap));
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() =>
            service.SwapTabletsAsync(swap with { OperationId = Guid.NewGuid() }).AsTask())).Code);
        var swapped = (await service.GetAsync(first))!;
        Assert.Equal(moved.Id, swapped.Tablet!.Id);
        Assert.Equal("甲位牌", Assert.Single(await service.ListAsync(hall, search: "甲法名")).CurrentHolders);
        Assert.Equal(family.Id, (await service.GetAsync(second))!.Tablet!.Id);
        var removal = new RemoveMemorialTablet(Guid.NewGuid(), moved.Id, swapped.Tablet.Revision);
        await Assert.ThrowsAsync<UseCaseException>(() => service.RemoveTabletAsync(removal).AsTask());
        await fixture.SignInAsync();
        await service.RemoveTabletAsync(removal);
        var vacant = (await service.GetAsync(first))!;
        Assert.Null(vacant.Tablet);
        Assert.Equal(UsageStatus.Vacant, vacant.Input.UsageStatus);
        Assert.Empty(await service.ListAsync(hall, search: "甲法名"));
        Assert.Equal(deceased, Assert.Single((await service.GetAsync(grave))!.Interments).Input.DeceasedRecordId);
    }

    [Fact]
    public async Task RecordingARightFillsOnlyUnknownHouseholdGraveStatus()
    {
        await fixture.SignInAsync();
        var service = Service;
        var site = Guid.NewGuid();
        var space = Guid.NewGuid();
        await service.SaveSiteAsync(new(Guid.NewGuid(), site, 0, new("本堂横", BurialSiteKind.Cemetery)));
        var scope = Assert.Single(await service.LocationsAsync(site)).Id;
        await service.SaveSpaceAsync(new(Guid.NewGuid(), space, 0, new(site, scope, "一", BurialSpaceKind.GravePlot)));
        var unknown = new Household { Id = Guid.NewGuid(), DisplayNameRaw = "旧家" };
        var explicitValue = new Household { Id = Guid.NewGuid(), DisplayNameRaw = "別家", GraveStatus = GraveStatus.NoGrave };
        using (var db = fixture.Database.OpenContext())
        {
            db.AddRange(unknown, explicitValue);
            await db.SaveChangesAsync();
        }
        foreach (var id in new[] { unknown.Id, explicitValue.Id })
            await service.RecordRightAsync(new(Guid.NewGuid(), Guid.NewGuid(), new(space, id)));
        using var read = fixture.Database.OpenContext();
        Assert.Equal(GraveStatus.HasGrave, read.Set<Household>().Single(row => row.Id == unknown.Id).GraveStatus);
        Assert.Equal(GraveStatus.NoGrave, read.Set<Household>().Single(row => row.Id == explicitValue.Id).GraveStatus);
    }

    public void Dispose() => fixture.Dispose();
}
