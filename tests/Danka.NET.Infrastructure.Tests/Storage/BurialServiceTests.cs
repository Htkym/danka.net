using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class BurialServiceTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private BurialService Service => new(fixture.Transactions, fixture.Session, fixture.Clock);

    [Fact, Trait("Acceptance", "T-BUR-01"), Trait("Acceptance", "T-BUR-02")]
    public async Task LocationTreeAndNumberScopePreserveRawCodeAndRejectMovesDuplicatesAndReuse()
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
        Assert.Equal("LOCATION_MOVE_UNSUPPORTED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveLocationAsync(floor1 with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Reason = "移動", Input = floor1.Input with { ParentId = floor2.LocationId } }).AsTask())).Code);
        var space = new SaveBurialSpace(Guid.NewGuid(), Guid.NewGuid(), 0, new(siteId, floor1.LocationId, " Ａ-０１ ", BurialSpaceKind.ColumbariumSlot));
        await service.SaveSpaceAsync(space);
        Assert.Equal(space.Input, Assert.Single(await service.SearchAsync(search: "a-01")).Input);
        var duplicate = space with { OperationId = Guid.NewGuid(), SpaceId = Guid.NewGuid(), Input = space.Input with { CodeRaw = "A-01" } };
        Assert.Equal("CONSTRAINT_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveSpaceAsync(duplicate).AsTask())).Code);
        await service.SaveSpaceAsync(duplicate with { OperationId = Guid.NewGuid(), SpaceId = Guid.NewGuid(), Input = duplicate.Input with { NumberingScopeNodeId = floor2.LocationId } });
        var deleted = await service.SetDeletedAsync(new(Guid.NewGuid(), space.SpaceId, 1, true, "誤登録"));
        Assert.Equal("CONSTRAINT_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveSpaceAsync(duplicate).AsTask())).Code);
        await service.SetDeletedAsync(new(Guid.NewGuid(), space.SpaceId, deleted.Revision, false, "復元"));
        Assert.Equal(2, (await service.SearchAsync(search: "A-01")).Count);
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
        await service.SaveSpaceAsync(space2 with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Reason = "所在確認待ち", Input = space2.Input with { UsageStatus = UsageStatus.Unknown } });
        Assert.Equal("INTERMENT_ALREADY_EXISTS", (await Assert.ThrowsAsync<UseCaseException>(() => service.RecordIntermentAsync(interment with { OperationId = Guid.NewGuid(), RecordId = Guid.NewGuid(), Input = interment.Input with { BurialSpaceId = space2.SpaceId } }).AsTask())).Code);
        Assert.Equal("SPACE_OCCUPIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveSpaceAsync(space1 with { OperationId = Guid.NewGuid(), ExpectedRevision = 1, Reason = "空きと誤入力", Input = space1.Input with { UsageStatus = UsageStatus.Vacant } }).AsTask())).Code);
        var correction = interment with { OperationId = Guid.NewGuid(), RecordId = Guid.NewGuid(), CorrectsRecordId = interment.RecordId, ExpectedCorrectedRevision = 1, Reason = "日付原文の誤記訂正", Input = interment.Input with { IntermentDate = new HistoricalDate { RawText = "戦後頃" } } };
        var right = new RecordBurialRight(Guid.NewGuid(), Guid.NewGuid(), new(space1.SpaceId, HolderPersonId: person));
        await service.RecordRightAsync(right);
        await fixture.SignInAsync("editor");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.RecordIntermentAsync(correction).AsTask())).Code);
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.RecordRightAsync(right with { OperationId = Guid.NewGuid(), RecordId = Guid.NewGuid(), CorrectsRecordId = right.RecordId, ExpectedCorrectedRevision = 1, Reason = "連絡先訂正" }).AsTask())).Code);
        await fixture.SignInAsync();
        await service.RecordIntermentAsync(correction);
        var details = Assert.Single(await service.SearchAsync(), value => value.Id == space1.SpaceId);
        Assert.Equal(UsageStatus.Unknown, details.Input.UsageStatus);
        Assert.Single(details.Rights); Assert.Equal(2, details.Interments.Count);
        Assert.Equal("戦前頃", details.Interments.Single(value => value.Status == CurrentRecordStatus.Voided).Input.IntermentDate!.RawText);
        Assert.Equal(correction.RecordId, details.Interments.Single(value => value.Status == CurrentRecordStatus.Current).Id);
        Assert.Equal("HAS_DEPENDENCIES", (await Assert.ThrowsAsync<UseCaseException>(() => service.SetDeletedAsync(new(Guid.NewGuid(), space1.SpaceId, 1, true, "削除試行")).AsTask())).Code);
    }

    public void Dispose() => fixture.Dispose();
}
