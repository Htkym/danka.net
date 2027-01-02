using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class RosterDraftTests
{
    [Fact]
    public void HouseholdDefaultsAndManualAmountsSurviveRevisionRebase()
    {
        var draft = RosterDraft.Family.Create();
        Assert.Matches("^H-[2-9A-HJKMNP-Z]{6}$", draft.Value.Input.HouseholdCode);
        Assert.True(draft.GeneratedCode);
        Assert.False(draft.SetCode("A-01", false).GeneratedCode);
        var edited = draft with { BuddhaCount = "３", MaintenanceFee = "１２０００" };
        var pending = (RosterDraft.Family)edited.Rebase(2);
        Assert.Equal(2, pending.Revision);
        Assert.Equal(2, pending.Value.Revision);
        Assert.Same(draft.Selection, pending.Selection);
        Assert.Equal(12000, pending.ForSave().MaintenanceFeeYen);
        Assert.Equal(3, pending.ForSave().BuddhaCountOverride);
        Assert.Null((pending with { BuddhaCount = "" }).ForSave().BuddhaCountOverride);
        Assert.Throws<Danka.NET.Application.Common.UseCaseException>(() => (pending with { BuddhaCount = "3?" }).ForSave());
        Assert.True(edited.ChangedFrom(draft));
    }

    [Fact]
    public void LivingNameTracksOnlyExplicitChangesAndCannotBeEditedAfterDeath()
    {
        var actor = Guid.NewGuid();
        var record = new DharmaNameVersion(Guid.NewGuid(), null, CurrentRecordStatus.Current, DateTimeOffset.UtcNow,
            new("旧字の寿号", "じゅごう", DharmaNameKind.Jugo, new() { RawText = "旧暦八月頃" }, "授与簿"), null);
        var initial = new PersonDetails(Guid.NewGuid(), 1, new("試験人物"), [], [], false) { DharmaNames = [record] };
        var history = record with { Status = CurrentRecordStatus.Historical, Input = new("旧名") };
        Assert.Equal("試験人物", NamePairText.Format(initial with { DharmaNames = [history] }));
        Assert.Equal("試験人物　｜　旧字の寿号", NamePairText.Format(initial with { DharmaNames = [history, record] }));
        var draft = new RosterDraft.Member(initial);
        Assert.Null(draft.NameChange(actor));
        var form = draft.LivingName!;
        var edit = draft with { LivingName = form with { Input = form.Input with { NameRaw = "訂正後" } } };
        Assert.True(edit.ChangedFrom(draft));
        Assert.True(edit.RequiresConfirmation(draft));
        Assert.Equal(new LivingNameChange(record.Id, record.Input with { NameRaw = "訂正後" }), edit.NameChange(actor));
        var date = draft with { LivingName = form with { GrantedOn = DateInput.Parse("2020年") } };
        Assert.True(date.ChangedFrom(draft));
        Assert.Equal("2020年", date.NameChange(actor)!.Input!.GrantedOn!.RawText);
        Assert.False((draft with { LivingName = form with { Input = form.Input with { NameRaw = "　" } } }).NameValid);
        var removed = draft with { LivingName = null };
        Assert.True(removed.RemovingName);
        Assert.Equal(new LivingNameChange(record.Id, null), removed.NameChange(actor));
        var deceased = new RosterDraft.Member(initial with { HasDeathRecord = true });
        Assert.Null(deceased.LivingName);
        Assert.False(deceased.RemovingName);
        Assert.Null(deceased.NameChange(actor));
    }

    [Fact]
    public void RevertingInlineFieldsLeavesNoChangeAndReselectingDoesNotDuplicateMembership()
    {
        var household = Guid.NewGuid();
        var saved = new RosterDraft.Member(new PersonDetails(Guid.NewGuid(), 1, new("架空"), [], [], false)).Link(household);
        var link = Assert.Single(saved.Link(household).Value.Households);
        var edited = saved with { Value = saved.Value with { Households = [link with { RelationshipRaw = "長男" }] } };
        Assert.True(edited.ChangedFrom(saved));
        Assert.False(edited.RequiresConfirmation(saved));
        var rebased = (RosterDraft.Member)edited.Rebase(2);
        Assert.Equal("長男", Assert.Single(rebased.Value.Households).RelationshipRaw);
        Assert.True((rebased with { Value = rebased.Value with { Households = [] } }).RequiresConfirmation(rebased));
        var reverted = edited with { Value = edited.Value with { Households = [link] } };
        Assert.False(reverted.ChangedFrom(saved));
        var operation = new PendingOperation();
        Guid Receipt(RosterDraft draft) => operation.For(draft, static (a, b) => !a.ChangedFrom(b));
        var submitted = Receipt(saved);
        Assert.Equal(submitted, Receipt(reverted));
        Assert.NotEqual(submitted, Receipt(edited));
        Assert.NotEqual(Receipt(edited), Receipt(new RosterDraft.Member(edited.Value with { Revision = 2 })));
        Assert.True((saved with { Birth = DateInput.Parse("昭和60年3月") }).ChangedFrom(saved));
    }
}
