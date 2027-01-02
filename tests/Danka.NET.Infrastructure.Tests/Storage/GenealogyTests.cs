using Danka.NET.Application.Common;
using Danka.NET.Application.Genealogy;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class GenealogyTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private GenealogyService Trees => new(fixture.Transactions, fixture.Session, fixture.Clock);

    [Fact]
    public async Task ANewRelativeAndAllLinksCommitTogetherWithOneReceipt()
    {
        await fixture.SignInAsync("editor");
        var home = await CreateFamilyAsync("架空山田家");
        var head = home.Members.Single(m => m.IsRepresentative).Id;
        var other = home.Members.Single(m => !m.IsRepresentative).Id;
        Assert.Empty(home.Links);
        var parent = new NewRelative(Guid.NewGuid(), home.HouseholdId!.Value, "架空 山田一郎", "いちろう",
            "架空院釋明信", "かくういん", new() { RawText = "明治三年春" }, "父");
        var command = new SaveKinship(Guid.NewGuid(), home.ContentChangeSequence,
            [new(Guid.NewGuid(), 0, new(parent.Id, head, KinshipKind.ParentChild, RelationLabelRaw: "実父")),
                Link(other, head, KinshipKind.Spouse)], parent);
        var sequence = await Trees.SaveAsync(command);
        Assert.Equal(sequence, await Trees.SaveAsync(command));
        var loaded = await Trees.GetAsync(new(null, parent.Id));
        Assert.Equal(3, loaded.Members.Count);
        var member = Assert.Single(loaded.Members, m => m.Id == parent.Id);
        Assert.Equal((parent.Name, parent.DharmaName, parent.DharmaReading, "明治三年春", "父"),
            (member.NameRaw, member.DharmaNameRaw, member.DharmaReadingRaw, member.DeathDate?.RawText, member.RelationshipRaw));
        Assert.Equal("故人　実父", FamilyCardText.Caption(member));
        Assert.Equal(2, loaded.Links.Count);
        var pair = loaded.Links.Single(l => l.Input.Kind == KinshipKind.Spouse).Input;
        Assert.True(pair.FirstPersonId.CompareTo(pair.SecondPersonId) < 0);
        using var db = fixture.Database.OpenContext();
        Assert.Equal(2, await db.Set<AuditEvent>().CountAsync(e => e.OperationId == command.OperationId && e.EntityType == "KinshipLink"));
        Assert.Single(db.Set<OperationReceipt>().Where(r => r.OperationId == command.OperationId));
        var duplicate = new SaveKinship(Guid.NewGuid(), sequence, [Link(head, other, KinshipKind.Spouse)]);
        Assert.Equal("KINSHIP_DUPLICATE", (await Assert.ThrowsAsync<UseCaseException>(() => Trees.SaveAsync(duplicate).AsTask())).Code);
        var child = new NewRelative(Guid.NewGuid(), home.HouseholdId.Value, "架空 三郎", null, "架空釋心", null, null, "長男");
        var cyclic = new SaveKinship(Guid.NewGuid(), sequence, [Link(head, child.Id), Link(child.Id, parent.Id)], child);
        Assert.Equal("KINSHIP_CYCLE", (await Assert.ThrowsAsync<UseCaseException>(() => Trees.SaveAsync(cyclic).AsTask())).Code);
        Assert.False(await db.Set<Person>().AnyAsync(p => p.Id == child.Id));
        Assert.False(await db.Set<AuditEvent>().AnyAsync(e => e.OperationId == cyclic.OperationId));
        var saved = await Trees.SaveAsync(cyclic with { Changes = [Link(head, child.Id), Link(other, child.Id)] });
        Assert.Equal(sequence + 1, saved);
        var tree = await Trees.GetAsync(new(home.HouseholdId));
        Assert.Equal("架空釋心", tree.Members.Single(m => m.Id == child.Id).DharmaNameRaw);
        Assert.Equal(4, tree.Links.Count);
    }

    [Fact]
    public async Task APersonWithoutAHouseholdDoesNotIncludeOtherFamiliesByDefault()
    {
        await fixture.SignInAsync();
        var person = new SavePerson(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空 独立"));
        await new PersonService(fixture.Transactions, fixture.Session, fixture.Clock).SaveAsync(person);
        var family = await CreateFamilyAsync("架空本家");
        var parent = family.Members.Single(m => m.IsRepresentative);
        await Trees.SaveAsync(new(Guid.NewGuid(), family.ContentChangeSequence, [Link(parent.Id, person.PersonId)]));
        var query = new GetFamilyTree(null, person.PersonId);
        var local = await Trees.GetAsync(query);
        Assert.Equal(person.PersonId, Assert.Single(local.Members).Id);
        Assert.Empty(local.Links);
        var expanded = await Trees.GetAsync(query with { IncludeRelatives = true });
        Assert.Equal(parent.Id, Assert.Single(expanded.Members, m => m.IsExternal).Id);
        Assert.Single(expanded.Links);
    }

    [Fact]
    public async Task ExternalRelativesAreOptInAndRemovingALinkDoesNotDeleteAPerson()
    {
        await fixture.SignInAsync();
        var home = await CreateFamilyAsync("架空本家");
        var branch = await CreateFamilyAsync("架空分家");
        var a = home.Members.First().Id;
        var b = branch.Members.First().Id;
        var c = branch.Members.Last().Id;
        var command = new SaveKinship(Guid.NewGuid(), branch.ContentChangeSequence, [Link(a, b), Link(b, c)]);
        await Trees.SaveAsync(command);
        var query = new GetFamilyTree(home.HouseholdId);
        var local = await Trees.GetAsync(query);
        Assert.Empty(local.Links);
        Assert.Equal(2, local.Members.Count);
        var full = await Trees.GetAsync(query with { IncludeRelatives = true });
        Assert.Equal(2, full.Members.Count(m => m.IsExternal));
        Assert.Equal(2, full.Links.Count);
        var link = full.Links.Single(l => l.Input.FirstPersonId == a);
        var change = new KinshipChange(link.Id, link.Revision, link.Input with { SortOrder = 3, NoteRaw = "寺務用" });
        var reorder = new SaveKinship(Guid.NewGuid(), full.ContentChangeSequence, [change]);
        var sequence = await Trees.SaveAsync(reorder);
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() =>
            Trees.SaveAsync(reorder with { OperationId = Guid.NewGuid() }).AsTask())).Code);
        var remove = new SaveKinship(Guid.NewGuid(), sequence, [change with { ExpectedRevision = 2, Deleted = true }]);
        await Trees.SaveAsync(remove);
        Assert.Empty((await Trees.GetAsync(query with { IncludeRelatives = true })).Links);
        Assert.Equal(2, (await Trees.GetAsync(new(branch.HouseholdId))).Members.Count);
        using var db = fixture.Database.OpenContext();
        var removed = db.Set<KinshipLink>().Single(l => l.Id == link.Id);
        Assert.True(removed.IsDeleted);
        Assert.Null(removed.DeleteReason);
        Assert.Equal(fixture.AdministratorId, removed.DeletedByUserId);
        Assert.Contains(db.Set<AuditEvent>(), e => e.OperationId == remove.OperationId && e.EntityId == link.Id && e.Action == "Delete");
        fixture.Session.Lock();
        await fixture.SignInAsync("viewer");
        Assert.Equal(2, (await Trees.GetAsync(query)).Members.Count);
        await Assert.ThrowsAsync<UseCaseException>(() => Trees.SaveAsync(command).AsTask());
    }

    private async Task<FamilyTree> CreateFamilyAsync(string title)
    {
        var homes = new HouseholdService(fixture.Transactions, fixture.Session, fixture.Clock);
        var result = await homes.RegisterAsync(new(Guid.NewGuid(), Guid.NewGuid(), new(title),
            new(new("架空 太郎"), "本人"), [new(new("架空 花子"), "妻")]));
        return await Trees.GetAsync(new(result.HouseholdId));
    }

    private static KinshipChange Link(Guid first, Guid second, KinshipKind kind = KinshipKind.ParentChild) =>
        new(Guid.NewGuid(), 0, new(first, second, kind));

    public void Dispose() => fixture.Dispose();
}
