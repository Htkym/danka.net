using Danka.NET.Application.Tables;
using Danka.NET.Domain.Tables;
using Danka.NET.Domain.Text;
using static Danka.NET.Domain.Tables.TableFieldKind;

namespace Danka.NET.UI.WinUI;

internal sealed class TableRoster
{
    internal sealed record Entry(Guid Id, string Name, string Detail, string Group)
    {
        public string SearchKey { get; } = SearchText.Normalize($"{Name} {Detail} {Group}");
    }

    private readonly Guid[] outputRows;
    private readonly Dictionary<Guid, Entry> byId;
    public long ContentSequence { get; }
    public bool HasHeadings { get; }

    public TableRoster(TablePdf rows)
    {
        ContentSequence = rows.ContentSequence;
        HasHeadings = rows.Groups.Any(group => group.Title.Length != 0);
        var entries = rows.Groups.SelectMany(group =>
        {
            var heading = group.Subtitle.Length == 0 ? group.Title : $"{group.Title}（{group.Subtitle}没）";
            return group.Rows.Select(row => new Entry(row.Id, row.Name,
                string.Join("　", row.Cells.Prepend(row.Reading).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct()), heading));
        }).ToArray();
        outputRows = entries.Select(item => item.Id).ToArray();
        byId = entries.GroupBy(item => item.Id).ToDictionary(group => group.Key, group =>
        {
            var first = group.First();
            if (group.Count() == 1) return first;
            return new Entry(first.Id, first.Name, string.Join(" / ", group.Select(item => item.Detail).Distinct()),
                string.Join("・", group.Select(item => item.Group).Distinct()));
        });
    }

    public static GetTableRows Query(TableTemplateDefinition definition, int year)
    {
        var selection = definition.Selection;
        if (selection.Mode == TableSelectionMode.ManualSelection)
            selection = selection with
            {
                Mode = TableSelectionMode.RuleFilter, GroupBy = TableGroupBy.None,
                RowSortOrder = RowSortOrder.KanaAsc, SavedTargetIds = null
            };
        TableSlotSpec[] details = definition.DataSource switch
        {
            TableDataSource.Person => [new(HouseholdName), new(LivingDharmaName)],
            TableDataSource.Deceased => [new(DharmaName), new(DeathDateRaw), new(HouseholdName)],
            _ => [new(RepresentativeName), new(DistrictName)]
        };
        return new(definition with
        {
            Selection = selection,
            Layout = new("", details, SkipEmptyGroups: definition.Layout.SkipEmptyGroups)
        }, year);
    }

    public int Count(Guid[]? manual, HashSet<Guid> omitted) => manual is null
        ? outputRows.Count(id => !omitted.Contains(id)) : manual.Count(byId.ContainsKey);

    public int Selected(Guid[]? manual, HashSet<Guid> omitted) => manual is null
        ? byId.Keys.Count(id => !omitted.Contains(id)) : manual.Count(byId.ContainsKey);

    public Entry[] Filter(string search, bool selectedOnly, Guid[]? manual, HashSet<Guid> omitted)
    {
        var key = SearchText.Normalize(search);
        IEnumerable<Entry> visible = byId.Values;
        if (selectedOnly)
            visible = manual is null ? byId.Values.Where(item => !omitted.Contains(item.Id)) :
                manual.Select(id => byId.TryGetValue(id, out var item) ? item : new Entry(id, "表示できない記録", "出力対象外", ""));
        return visible.Where(item => item.SearchKey.Contains(key, StringComparison.Ordinal)).ToArray();
    }

    public static Guid[] Select(Guid[] current, IEnumerable<Guid> targets, bool include) =>
        include ? current.Union(targets).ToArray() : current.Except(targets).ToArray();

    public static TableSelectionSpec TemplateSelection(TableSelectionSpec saved, TableSelectionSpec active, TableSelectionSpec edited) =>
        active.Mode != edited.Mode ? edited : edited with
        {
            DistrictIds = edited.DistrictIds == active.DistrictIds ? saved.DistrictIds : edited.DistrictIds,
            CategoryIds = edited.CategoryIds == active.CategoryIds ? saved.CategoryIds : edited.CategoryIds,
            IncludeUnconfirmedDates = edited.IncludeUnconfirmedDates == active.IncludeUnconfirmedDates
                ? saved.IncludeUnconfirmedDates : edited.IncludeUnconfirmedDates,
            RowSortOrder = edited.RowSortOrder == active.RowSortOrder ? saved.RowSortOrder : edited.RowSortOrder,
            SavedTargetIds = saved.SavedTargetIds
        };
}
