using Danka.NET.Application.Burial;
using Danka.NET.Domain.Records;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class BurialHouseholdFilterTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();

    [Fact, Trait("Acceptance", "T-BUR-08")]
    public async Task ExactHouseholdFilterFindsCurrentRightsAndIntermentsBeforePaging()
    {
        await fixture.SignInAsync();
        var service = new BurialService(fixture.Transactions, fixture.Session, fixture.Clock);
        var siteId = Guid.NewGuid();
        await service.SaveSiteAsync(new(Guid.NewGuid(), siteId, 0, new("架空墓地", BurialSiteKind.Cemetery)));
        var rootId = Assert.Single(await service.LocationsAsync(siteId)).Id;
        var householdId = Guid.NewGuid();
        var otherHouseholdId = Guid.NewGuid();
        var rightSpace = Space("Z01");
        var intermentSpace = Space("Z02");
        var voidedRightSpace = Space("Z03");
        var removedLinkSpace = Space("Z04");
        var voidedIntermentSpace = Space("Z05");
        var otherSpace = Space("Z06");
        var deceased = Deceased();
        var removedLinkDeceased = Deceased();
        var voidedDeceased = Deceased();
        using (var db = fixture.Database.OpenContext())
        {
            db.AddRange(Enumerable.Range(0, 101).Select(index => Space($"A{index:000}")));
            db.AddRange(rightSpace, intermentSpace, voidedRightSpace, removedLinkSpace, voidedIntermentSpace, otherSpace,
                new Household { Id = householdId, DisplayNameRaw = "対象世帯" },
                new Household { Id = otherHouseholdId, DisplayNameRaw = "別世帯" },
                deceased.Person, deceased.Record, removedLinkDeceased.Person, removedLinkDeceased.Record, voidedDeceased.Person, voidedDeceased.Record,
                new BurialRight { Id = Guid.NewGuid(), BurialSpaceId = rightSpace.Id, HouseholdId = householdId },
                new BurialRight { Id = Guid.NewGuid(), BurialSpaceId = voidedRightSpace.Id, HouseholdId = householdId, Status = CurrentRecordStatus.Voided },
                new BurialRight { Id = Guid.NewGuid(), BurialSpaceId = otherSpace.Id, HouseholdId = otherHouseholdId },
                new DeceasedHouseholdLink { Id = Guid.NewGuid(), DeceasedRecordId = deceased.Record.Id, HouseholdId = householdId },
                new DeceasedHouseholdLink { Id = Guid.NewGuid(), DeceasedRecordId = removedLinkDeceased.Record.Id, HouseholdId = householdId,
                    IsDeleted = true, DeletedAtUtc = fixture.Clock.GetUtcNow(), DeletedByUserId = fixture.AdministratorId, DeleteReason = "架空の関係解除" },
                new DeceasedHouseholdLink { Id = Guid.NewGuid(), DeceasedRecordId = voidedDeceased.Record.Id, HouseholdId = householdId },
                new IntermentRecord { Id = Guid.NewGuid(), BurialSpaceId = intermentSpace.Id, DeceasedRecordId = deceased.Record.Id },
                new IntermentRecord { Id = Guid.NewGuid(), BurialSpaceId = removedLinkSpace.Id, DeceasedRecordId = removedLinkDeceased.Record.Id },
                new IntermentRecord { Id = Guid.NewGuid(), BurialSpaceId = voidedIntermentSpace.Id, DeceasedRecordId = voidedDeceased.Record.Id, Status = CurrentRecordStatus.Voided });
            await db.SaveChangesAsync();
        }

        var list = await service.ListAsync(householdId: householdId);
        Assert.Equal([rightSpace.Id, intermentSpace.Id], list.Select(row => row.Id));
        Assert.Equal("対象世帯", list[0].CurrentHolders);
        Assert.Equal("", list[1].CurrentHolders);
        Assert.Equal(rightSpace.Id, Assert.Single(await service.ListAsync(siteId, rootId, householdId: householdId, take: 1)).Id);
        var handler = new GetBurialSpacesHandler(service);
        var first = await handler.HandleAsync(new GetBurialSpaces(HouseholdId: householdId, Take: 1), CancellationToken.None);
        var second = await handler.HandleAsync(new GetBurialSpaces(HouseholdId: householdId, Skip: 1, Take: 1), CancellationToken.None);
        Assert.Equal(rightSpace.Id, Assert.Single(first).Id);
        Assert.Equal(intermentSpace.Id, Assert.Single(second).Id);
        Assert.Empty(await handler.HandleAsync(new GetBurialSpaces(HouseholdId: householdId, Skip: 2), CancellationToken.None));

        BurialSpace Space(string code) => new() { Id = Guid.NewGuid(), BurialSiteId = siteId, NumberingScopeNodeId = rootId, CodeRaw = code, CodeKey = code };
        static (Person Person, DeceasedRecord Record) Deceased()
        {
            var person = new Person { Id = Guid.NewGuid(), NameRaw = "架空故人" };
            return (person, new DeceasedRecord { Id = Guid.NewGuid(), PersonId = person.Id, SecularNameRaw = "架空故人" });
        }
    }

    public void Dispose() => fixture.Dispose();
}
