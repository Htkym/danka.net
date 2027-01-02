using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Settings;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class DirectorySettingsTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();

    [Fact, Trait("Acceptance", "T-ARC-03")]
    public async Task TempleNameKeepsRawTextAndCommitsOneAuditedReceiptWithConflictProtection()
    {
        await fixture.SignInAsync();
        var service = new DirectorySettingsService(fixture.Transactions, fixture.Session, fixture.Clock);
        var before = await service.GetAsync();
        var request = new SaveTempleName(Guid.NewGuid(), before.ContentChangeSequence, "架空𠮷野寺　");
        var saved = await service.SaveTempleNameAsync(request);
        var retry = await service.SaveTempleNameAsync(request);
        Assert.Equal(saved.TempleNameRaw, retry.TempleNameRaw);
        Assert.Equal(saved.ContentChangeSequence, retry.ContentChangeSequence);
        Assert.Equal(saved.Lookups, retry.Lookups);
        Assert.Equal(request.TempleNameRaw, (await service.GetAsync()).TempleNameRaw);
        Assert.Equal(before.ContentChangeSequence + 1, saved.ContentChangeSequence);
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveTempleNameAsync(request with { OperationId = Guid.NewGuid() }).AsTask())).Code);
        Assert.Equal("OPERATION_MISMATCH", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveTempleNameAsync(request with { TempleNameRaw = "別の寺院名" }).AsTask())).Code);
        using var db = fixture.Database.OpenContext();
        Assert.Equal(1, await db.Set<OperationReceipt>().CountAsync(row => row.OperationId == request.OperationId));
        Assert.Equal(1, await db.Set<AuditEvent>().CountAsync(row => row.OperationId == request.OperationId && row.Action == "RenameTemple"));
    }

    [Fact, Trait("Acceptance", "T-LED-01"), Trait("Acceptance", "T-LED-02"), Trait("Acceptance", "T-AUTH-01")]
    public async Task InactiveLookupRemainsOnExistingHouseholdsButCannotBeNewlyAssignedOrChangedByViewer()
    {
        await fixture.SignInAsync();
        var service = new DirectorySettingsService(fixture.Transactions, fixture.Session, fixture.Clock);
        var request = new SaveHouseholdLookup(Guid.NewGuid(), Guid.NewGuid(), 0, LookupKind.District, "N", "北地区𠮷", 1, true);
        var district = await service.SaveLookupAsync(request);
        Assert.Equal(district, await service.SaveLookupAsync(request));
        var households = new HouseholdService(fixture.Transactions, fixture.Session, fixture.Clock);
        var input = new HouseholdInput("架空世帯", DistrictId: district.Id);
        var household = await households.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, input));
        var inactive = await service.SaveLookupAsync(request with { OperationId = Guid.NewGuid(), ExpectedRevision = district.Revision, IsActive = false });
        Assert.Equal(2, inactive.Revision);
        await households.SaveAsync(new(Guid.NewGuid(), household.HouseholdId, household.Revision, input with { NoteRaw = "地区は保持する" }));
        Assert.Equal(household.HouseholdId, Assert.Single(await households.SearchAsync(districtId: district.Id)).Id);
        Assert.Equal("REFERENCE_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => households.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, input)).AsTask())).Code);
        Assert.Equal("LOOKUP_KIND_IMMUTABLE", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveLookupAsync(request with
        { OperationId = Guid.NewGuid(), ExpectedRevision = inactive.Revision, Kind = LookupKind.HouseholdCategory }).AsTask())).Code);
        Assert.Equal("CONSTRAINT_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveLookupAsync(request with
        { OperationId = Guid.NewGuid(), Id = Guid.NewGuid() }).AsTask())).Code);
        await fixture.SignInAsync("viewer");
        Assert.False(Assert.Single((await service.GetAsync()).Lookups).IsActive);
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.SaveLookupAsync(request with { OperationId = Guid.NewGuid() }).AsTask())).Code);
    }

    [Fact]
    public async Task AutomaticCodesRespectInactiveRowsAndReorderWithinOneKindEvenWithTiedRanks()
    {
        await fixture.SignInAsync();
        var service = new DirectorySettingsService(fixture.Transactions, fixture.Session, fixture.Clock);
        var legacy = new SaveHouseholdLookup(Guid.NewGuid(), Guid.NewGuid(), 0, LookupKind.District, "D-001", "西", 0, false);
        var west = await service.SaveLookupAsync(legacy);
        var next = legacy with { OperationId = Guid.NewGuid(), Id = Guid.NewGuid(), Code = null, LabelRaw = "東", IsActive = true };
        var east = await service.SaveLookupAsync(next);
        Assert.Equal("D-002", east.Code);
        var category = await service.SaveLookupAsync(next with
        {
            OperationId = Guid.NewGuid(), Id = Guid.NewGuid(), Code = "", LabelRaw = "檀家", Kind = LookupKind.HouseholdCategory
        });
        Assert.Equal("C-001", category.Code);
        var move = new MoveHouseholdLookup(Guid.NewGuid(), east.Id, east.Revision, west.Id, west.Revision, true);
        var moved = await service.MoveLookupAsync(move);
        Assert.Equal(moved.Lookups, (await service.GetAsync()).Lookups);
        Assert.Equal(moved.Lookups, (await service.MoveLookupAsync(move)).Lookups);
        Assert.Equal([east.Id, west.Id, category.Id], moved.Lookups.Select(row => row.Id));
        Assert.Equal(category, moved.Lookups[^1]);
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() =>
            service.MoveLookupAsync(move with { OperationId = Guid.NewGuid() }).AsTask())).Code);
        var back = move with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = moved.Lookups[0].Revision,
            ExpectedNeighborRevision = moved.Lookups[1].Revision, Up = false
        };
        await service.MoveLookupAsync(back);
        var original = await service.GetAsync();
        Assert.Equal([west.Id, east.Id, category.Id], original.Lookups.Select(row => row.Id));
        var renamed = await service.SaveLookupAsync(next with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = original.Lookups[1].Revision, LabelRaw = "東地区"
        });
        Assert.Equal(east.Code, renamed.Code);
        await fixture.SignInAsync("editor");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.MoveLookupAsync(move).AsTask())).Code);
    }

    [Fact]
    public async Task BasicSettingsCommitLockAndNameTogetherWithoutReplacingBackupConfiguration()
    {
        await fixture.SignInAsync();
        using (var db = fixture.Database.OpenContext())
        {
            db.Add(new ProtectionSettings { Id = Guid.NewGuid(), RecoveryKeyId = Guid.NewGuid(), RetainedBackupCount = 54 });
            await db.SaveChangesAsync();
        }
        var service = new DirectorySettingsService(fixture.Transactions, fixture.Session, fixture.Clock);
        var before = await service.GetAsync();
        var request = new SaveTempleName(Guid.NewGuid(), before.ContentChangeSequence, "架空寺", 15);
        await Assert.ThrowsAsync<UseCaseException>(() => service.SaveTempleNameAsync(request with { AutoLockMinutes = 0 }).AsTask());
        Assert.Equal(before.TempleNameRaw, (await service.GetAsync()).TempleNameRaw);
        var saved = await service.SaveTempleNameAsync(request);
        Assert.Equal(before.ContentChangeSequence + 1, saved.ContentChangeSequence);
        Assert.Equal(TimeSpan.FromMinutes(15), fixture.Session.TimeUntilLock);
        using var read = fixture.Database.OpenContext();
        var settings = await read.Set<ProtectionSettings>().SingleAsync();
        Assert.Equal(54, settings.RetainedBackupCount);
        Assert.Equal(15, settings.AutoLockMinutes);
        Assert.Equal(2, await read.Set<AuditEvent>().CountAsync(row => row.OperationId == request.OperationId));
    }

    public void Dispose() => fixture.Dispose();
}
