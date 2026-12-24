using Danka.NET.Application.Ledger;
using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class RosterDraftTests
{
    [Fact]
    public void RevertingInlineFieldsLeavesNoChangeAndReselectingDoesNotDuplicateMembership()
    {
        var household = Guid.NewGuid();
        var saved = new RosterDraft.Member(new PersonDetails(Guid.NewGuid(), 1, new("架空"), [], [], false)).Link(household);
        var link = Assert.Single(saved.Link(household).Value.Households);
        var edited = saved with { Value = saved.Value with { Households = [link with { RelationshipRaw = "長男" }] } };
        Assert.True(edited.ChangedFrom(saved));
        var reverted = edited with { Value = edited.Value with { Households = [link] } };
        Assert.False(reverted.ChangedFrom(saved));
        Assert.True((saved with { Birth = DateInput.Parse("昭和60年3月") }).ChangedFrom(saved));
    }
}
