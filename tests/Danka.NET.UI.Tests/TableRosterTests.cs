using Danka.NET.Application.Tables;
using Danka.NET.Domain.Tables;
using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class TableRosterTests
{
    [Fact]
    public void ChangingSortDoesNotSaveTemporaryFiltersOrPicks()
    {
        var saved = TableTemplates.Default("nenkaibyou").Selection;
        var filtered = saved with { DistrictIds = [Guid.NewGuid()], IncludeUnconfirmedDates = true };
        var sorted = filtered with { RowSortOrder = RowSortOrder.KanaAsc };
        Assert.Equal(saved with { RowSortOrder = RowSortOrder.KanaAsc },
            TableRoster.TemplateSelection(saved, filtered, sorted));

        var manual = TableTemplates.Default("manual-vertical").Selection;
        var picked = manual with { SavedTargetIds = [Guid.NewGuid()] };
        Assert.Equal(manual with { GroupBy = TableGroupBy.Category },
            TableRoster.TemplateSelection(manual, picked, picked with { GroupBy = TableGroupBy.Category }));
    }

    [Fact]
    public void ManualListStartsWithEveryoneAndPrintsOnlyPicksInOrderAcrossSearches()
    {
        var first = new TableRow(Guid.NewGuid(), "髙橋 一郎", ["南町"]) { Reading = "たかはしいちろう" };
        var second = new TableRow(Guid.NewGuid(), "髙橋 一郎", ["北町"]) { Reading = "たかはしいちろう" };
        var picks = new[] { second.Id };
        var definition = TableTemplates.Default("manual-vertical");
        definition = definition with { Selection = definition.Selection with { SavedTargetIds = picks } };
        var query = TableRoster.Query(definition, 2027);
        Assert.Equal(TableSelectionMode.RuleFilter, query.Definition.Selection.Mode);
        Assert.Null(query.Definition.Selection.SavedTargetIds);
        var list = new TableRoster(new("", query.Definition, [], [new("", "", [first, second])]));
        Assert.Equal(2, list.Filter("高橋一郎", false, picks, []).Length);
        Assert.Equal(2, list.Filter("タカハシ", false, picks, []).Length);
        var matches = list.Filter("南町", false, picks, []);
        var updated = TableRoster.Select(picks, matches.Select(row => row.Id).Append(second.Id), true);
        Assert.Equal([second.Id, first.Id], list.Filter("", true, updated, []).Select(row => row.Id));
        Assert.Equal([first.Id], TableRoster.Select(updated, [second.Id], false));
        Assert.Equal([second.Id], definition.Selection.SavedTargetIds);
    }

    [Fact]
    public void RemovingAMissingSelectionDoesNotDropTheOtherEntries()
    {
        var missing = Guid.NewGuid();
        var valid = new TableRow(Guid.NewGuid(), "山田", []);
        var list = new TableRoster(new("", TableTemplates.Default("manual-vertical"), [], [new("", "", [valid])]));
        Guid[] ids = [missing, valid.Id];
        Assert.Equal(1, list.Count(ids, []));
        var shown = list.Filter("", true, ids, []);
        Assert.Equal(missing, shown[0].Id);
        Assert.Equal([valid.Id], TableRoster.Select(ids, [shown[0].Id], false));
    }

    [Fact]
    public void PrintedRowsMayShareAnIdentityAcrossGroupsButOneToggleCoversThemAll()
    {
        var subject = new TableRow(Guid.NewGuid(), "山田 太郎", ["釋明信"]);
        var list = new TableRoster(new("", TableTemplates.Default("nenkaibyou"), [],
            [new("第一地区", "", [subject]), new("第二地区", "", [subject])]));
        Assert.Single(list.Filter("釋明信", false, null, []));
        Assert.Single(list.Filter("第二地区", false, null, []));
        Assert.Equal(1, list.Selected(null, []));
        Assert.Equal(2, list.Count(null, []));
        Assert.Empty(list.Filter("", true, null, [subject.Id]));
        Assert.Equal(0, list.Count(null, [subject.Id]));
    }
}
