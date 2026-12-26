using Danka.NET.Application.Burial;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.UI.WinUI;
using static Danka.NET.UI.WinUI.BurialForm;

namespace Danka.NET.Tests;

public sealed class BurialFormTests
{
    [Fact]
    public void SeriesAcceptsFullWidthNumbersAndRequiresEvidenceOnlyForCheckedLocations()
    {
        var initial = new Series(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), BurialSpaceKind.GravePlot);
        var series = initial with { Prefix = "東-A-", First = "１", Digits = "２", Count = "５０" };
        Assert.Equal("東-A-01 ～ 東-A-50　50件", series.Preview);
        Assert.True(series.CanSubmit(initial, ""));
        Assert.False((series with { Confirmed = true }).CanSubmit(initial, ""));
        Assert.Null((series with { Evidence = "未確定" }).Command(Guid.NewGuid()).LocationEvidence);
        Assert.Equal(RestrictionStatus.Unknown, series.Command(Guid.NewGuid()).Restriction);
        Assert.False(RolePermissions.Allows(UserRole.Viewer, series.Access));
    }

    [Fact]
    public void CorrectionsRequireAChangedRecordAndAnAdministratorReason()
    {
        var space = Guid.NewGuid();
        var holder = Guid.NewGuid();
        var baseline = new Right(Guid.NewGuid(), null, 0, new(space), new());
        var first = baseline with { Input = baseline.Input with { HolderPersonId = holder } };
        Assert.False(baseline.CanSubmit(null, ""));
        Assert.True(first.CanSubmit(baseline, ""));
        Assert.True(RolePermissions.Allows(UserRole.Editor, first.Access));

        var correction = first with { Id = Guid.NewGuid(), PriorId = first.Id, Revision = 1 };
        var edited = correction with { Input = correction.Input with { ContactNoteRaw = "原本照合" } };
        Assert.False(correction.CanSubmit(correction, "訂正"));
        Assert.False(edited.CanSubmit(correction, "　"));
        Assert.True(edited.CanSubmit(correction, "転記誤り"));
        Assert.False(RolePermissions.Allows(UserRole.Editor, edited.Access));
        Assert.True(RolePermissions.Allows(UserRole.Administrator, edited.Access));

        var item = new Interment(Guid.NewGuid(), first.Id, 2, new(Guid.NewGuid(), space), new());
        Assert.False(RolePermissions.Allows(UserRole.Editor, item.Access));
        Assert.False(item.CanSubmit(item, "転記誤り"));
        Assert.True((item with { Date = DateInput.Parse("2020年") }).CanSubmit(item, "転記誤り"));
    }

    [Fact]
    public void OperationalHistoryRequiresAnEditorDateReasonAndUsableDestination()
    {
        var id = Guid.NewGuid();
        var space = Guid.NewGuid();
        var date = DateInput.Parse("令和八年");
        var target = new BurialTarget(space, 1, "東一番", UsageStatus.Vacant, RestrictionStatus.None);
        var move = new Transfer(Guid.NewGuid(), id, 1, Guid.NewGuid(), EntryKind.Reburial, date, target);
        BurialForm[] entries = [
            new Right(Guid.NewGuid(), id, 1, new(space, HolderPersonId: Guid.NewGuid()), date, true),
            new Relinquish(Guid.NewGuid(), id, 1, 1, UsageStatus.UnderMaintenance, date),
            move, move with { Kind = EntryKind.Split }
        ];
        Assert.All(entries, entry =>
        {
            Assert.True(RolePermissions.Allows(UserRole.Editor, entry.Access));
            Assert.False(RolePermissions.Allows(UserRole.Viewer, entry.Access));
            Assert.True(entry.Consequential);
            Assert.False(entry.Correction);
            Assert.False(entry.CanSubmit(null, "　"));
            Assert.True(entry.CanSubmit(null, "原本照合"));
        });
        Assert.False((move with { Target = null }).CanSubmit(null, "原本照合"));
        Assert.False((move with { Date = new() }).CanSubmit(null, "原本照合"));
        Assert.False((move with { Target = target with { Usage = UsageStatus.UnderMaintenance } }).CanSubmit(null, "原本照合"));
    }

    [Fact]
    public void VoidsAndTrashAreNeverOrdinaryDataEntry()
    {
        var id = Guid.NewGuid();
        BurialForm[] actions = [new CancelInterment(id, 1), new VoidRight(id, 2), new DeleteSpace(id, 3, true), new DeleteSpace(id, 4, false)];
        Assert.All(actions, action =>
        {
            Assert.False(RolePermissions.Allows(UserRole.Editor, action.Access));
            Assert.False(action.CanSubmit(action, ""));
            Assert.True(action.CanSubmit(action, "原本に記載なし"));
        });
    }

    [Fact]
    public void MarkingALocationConfirmedRequiresEvidenceBeforeSave()
    {
        var space = new Space(Guid.NewGuid(), 1, new(Guid.NewGuid(), Guid.NewGuid(), "A-01", BurialSpaceKind.GravePlot));
        var confirmed = space with { Input = space.Input with { CheckStatus = VerificationStatus.Confirmed } };
        Assert.False(confirmed.CanSubmit(space, "現地照合"));
        var documented = confirmed with { Input = confirmed.Input with { CheckReasonRaw = "区画標と台帳が一致" } };
        Assert.True(documented.CanSubmit(space, "現地照合"));
        Assert.False(documented.CanSubmit(space, ""));
    }

    [Fact]
    public void TreeFilterUsesAncestorsAndDistinguishesIdenticallyNamedRows()
    {
        var site = Guid.NewGuid();
        var root = new LocationDetails(Guid.NewGuid(), 1, site, null, LocationKind.Root, "全体", null, 0);
        var east = new LocationDetails(Guid.NewGuid(), 1, site, root.Id, LocationKind.Area, "東", null, 1);
        var west = east with { Id = Guid.NewGuid(), NameRaw = "西" };
        var first = new LocationDetails(Guid.NewGuid(), 1, site, east.Id, LocationKind.Room, "一", null, 0);
        var other = first with { Id = Guid.NewGuid(), ParentId = west.Id };
        var tree = new BurialTree([root, east, west, first, other]);
        Assert.True(tree.Contains(east.Id, first.Id));
        Assert.True(tree.Contains(east.Id, east.Id));
        Assert.False(tree.Contains(east.Id, other.Id));
        Assert.Equal("全体 › 東 › 一", tree.Path(first.Id));
        Assert.Equal("全体 › 西 › 一", tree.Path(other.Id));
    }
}
