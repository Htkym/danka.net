using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class MemorialAddressTests
{
    [Fact]
    public async Task AddressBookIncludesOnlyRequestedHouseholdsAndNeverMailsToADeceasedRepresentative()
    {
        using var workspace = new WorkspaceFixture();
        await workspace.SignInAsync();
        var person = Guid.NewGuid();
        var home = Guid.NewGuid();
        var district = new BasicLookup { Id = Guid.NewGuid(), Kind = LookupKind.District, Code = "E", LabelRaw = "東地区" };
        var category = new BasicLookup { Id = Guid.NewGuid(), Kind = LookupKind.HouseholdCategory, Code = "M", LabelRaw = "檀家" };
        await using (var db = workspace.Database.OpenContext())
        {
            db.AddRange(district, category);
            await db.SaveChangesAsync();
        }
        await new PersonService(workspace.Transactions, workspace.Session, workspace.Clock)
            .SaveAsync(new(Guid.NewGuid(), person, 0, new("架空代表者")));
        var households = new HouseholdService(workspace.Transactions, workspace.Session, workspace.Clock);
        await households.SaveAsync(new(Guid.NewGuid(), home, 0,
            new("架空世帯", null, "123-4567", "架空町", "000", district.Id, category.Id, person)));
        await households.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new("別世帯")));
        await using (var read = await workspace.Transactions.BeginAsync(default))
        {
            var address = Assert.Single(await read.Memorials.ReadAddressesAsync([home, home], default)).Value;
            Assert.Equal(new MemorialAddress(home, "架空世帯", "架空代表者", "123-4567", "架空町", "000", district.Id, "東地区", "檀家"), address);
            Assert.True(address.CanMail);
        }
        var deathId = Guid.NewGuid();
        await using (var legacy = workspace.Database.OpenContext())
        {
            legacy.Add(new DeceasedRecord
            {
                Id = deathId, PersonId = person, SecularNameRaw = "架空故人", SecularSearchKey = "架空故人",
                DeathDate = new HistoricalDate { RawText = "不詳" }
            });
            await legacy.SaveChangesAsync();
        }
        var entry = await new PersonService(workspace.Transactions, workspace.Session, workspace.Clock).GetAsync(person);
        Assert.Equal(deathId, entry!.Death!.Id);
        Assert.Equal("不詳", entry.Death.DeathDate.RawText);
        await using var after = await workspace.Transactions.BeginAsync(default);
        var retired = Assert.Single(await after.Memorials.ReadAddressesAsync([home], default)).Value;
        Assert.False(retired.CanMail);
        Assert.Null(retired.RepresentativeName);
    }
}
