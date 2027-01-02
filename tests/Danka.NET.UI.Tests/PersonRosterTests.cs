using Danka.NET.Application.Ledger;
using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class PersonRosterTests
{
    [Fact]
    public void SearchIncludesNamesakesAcrossPagesAndPreservesDetailsForIdentification()
    {
        var first = Person("髙橋 健一", "南町") with { ReadingRaw = "たかはしけんいち", BirthDateRaw = "昭和42年", DharmaNameRaw = "釋清光" };
        var second = Person("髙橋 健一", "北町") with
        {
            ReadingRaw = "たかはしけんいち", Aliases = "渡邊", AliasReadings = "わたなべ", PhoneRaw = "０３－１２３４－００００", IsDeceased = true
        };
        var others = Enumerable.Range(1, 40).Select(i => Person($"髙橋 {i}", "本町"));
        var roster = new PersonRoster([first, .. others, second], PersonPurpose.Subject);

        Assert.Equal(42, roster.Filter("").Length);
        Assert.Equal(42, roster.Filter("高 橋").Length);
        Assert.Equal([first, second], roster.Filter("ﾀｶﾊｼｹﾝｲﾁ"));
        Assert.Equal(first, Assert.Single(roster.Filter("昭和４２")));
        Assert.Equal(first, Assert.Single(roster.Filter("釋清")));
        Assert.Equal(second, Assert.Single(roster.Filter("北町")));
        Assert.Equal(second, Assert.Single(roster.Filter("渡辺")));
        Assert.Equal(second, Assert.Single(roster.Filter("ワタナベ")));
        Assert.Equal(second, Assert.Single(roster.Filter("0312340000")));
        Assert.Empty(roster.Filter("西町"));
    }

    [Fact]
    public void SuccessorsStartWithHouseholdMembersAndOnlyRelationshipsAllowDeceasedPeople()
    {
        var outside = Person("青木 一郎", "青木家");
        var subject = Person("田中 美子", "田中家");
        var member = Person("田中 花子", "田中家");
        var deceased = Person("田中 太郎", "田中家") with { IsDeceased = true };
        var deleted = Person("田中 豊", "田中家") with { IsDeleted = true };
        PersonListRow[] people = [outside, subject, deceased, member, deleted];
        var successors = new PersonRoster(people, PersonPurpose.Successor, new HashSet<Guid> { subject.Id },
            new HashSet<Guid> { member.Id, subject.Id, deceased.Id });
        var related = new PersonRoster(people, PersonPurpose.Related, new HashSet<Guid> { subject.Id, member.Id });

        Assert.Equal([member, outside], successors.Filter(""));
        Assert.Equal([deceased], related.Filter("田中家"));
    }

    private static PersonListRow Person(string name, string home) => new(Guid.NewGuid(), false, name, null, null, null, null, "", home, null);
}
