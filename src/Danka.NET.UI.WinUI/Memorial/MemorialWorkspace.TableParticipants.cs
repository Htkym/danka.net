using Danka.NET.Application.Tables;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Tables;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private TableRoster? tableRoster;
    private readonly HashSet<Guid> omitted = [];
    private CancellationTokenSource? readingTable;
    private string tableReadError = "", tableSearch = "";
    private int tablePage;
    private bool selectedOnly;

    private bool Manual => tableSelection.Mode == TableSelectionMode.ManualSelection;
    private bool Annual => tableSelection.Mode == TableSelectionMode.MemorialYearRule;
    private Guid[] ManualIds => tableSelection.SavedTargetIds ?? [];
    private int SelectedCount => tableRoster?.Selected(Manual ? ManualIds : null, omitted) ?? 0;
    private bool YearValid => !Annual || NumericInput.TryParse(tableYearInput, out var value) && value == tableYear;

    private void RefreshTable(bool reset = true)
    {
        StopTableWork(keepPage: !reset && YearValid);
        if (reset)
        {
            omitted.Clear();
            tablePage = 0;
            tableRoster = null;
        }
        tableReadError = "";
        if (tableDraft is not { } draft || !YearValid) return;
        _ = ReadRowsAsync(TableRoster.Query(draft.Definition with { Selection = tableSelection }, tableYear));
    }

    private async Task ReadRowsAsync(GetTableRows request)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(SessionToken);
        readingTable = pending;
        try
        {
            var rows = await Send(Permission.ExportLedgerPdf, (bus, token) => bus.SendAsync(request, token), pending.Token);
            EnsureActive(pending.Token);
            if (readingTable != pending) return;
            tableRoster = new TableRoster(rows);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (pending.IsCancellationRequested || readingTable != pending) return;
            tableReadError = ErrorMessage(e);
            tableRoster = null;
        }
        finally
        {
            if (readingTable == pending)
            {
                readingTable = null;
                if (!pending.IsCancellationRequested)
                {
                    RefreshPreview();
                    Changed();
                }
            }
        }
    }

    private Element TableParticipants()
    {
        var manual = Manual;
        var source = tableDraft!.Id;
        var filtered = tableSelection.DistrictIds is not null || tableSelection.CategoryIds is not null;
        var controls = VStack(8,
            Annual ? TableYearBar() : null,
            Toolbar(Search("TableSearch", tableSearch, text =>
            {
                if (source != tableDraft?.Id || tableStep != 0) return;
                tableSearch = text;
                tablePage = 0;
                Changed();
            }, Definition.DataSource == TableDataSource.Household ? "世帯名・代表者で検索" : "氏名・よみ・世帯名で検索")
                .WithKey("Search-" + selectedOnly),
                !manual ? DropDownButton(filtered ? "絞込中" : "絞り込み", ContentFlyout(TableFilters().Width(320)))
                    .AutomationId("TableFilterToggle").AutomationName(filtered ? "地区・区分で絞り込み中" : "絞り込み") : null),
            Toolbar(Switcher("TableList", ["すべて", "選択中"], selectedOnly ? 1 : 0, index =>
            {
                selectedOnly = index == 1;
                tableSearch = "";
                tablePage = 0;
                Changed();
            }), Label($"{SelectedCount:N0}件 選択中", 14, true).AutomationId("TableSelectedCount").Margin(bottom: 6)));
        return WithToolbar(controls, TableRecordList());
    }

    private Element TableYearBar()
    {
        void SetYear(int value) => ChangeYear(value.ToString());
        void ChangeYear(string text)
        {
            if (Busy) return;
            tableYearInput = text;
            if (NumericInput.TryParse(text, out var target) && target is >= 1 and <= 9999)
                tableYear = target;
            RefreshTable();
            Changed();
        }
        var shortcuts = HStack(6,
            Btn("TablePreviousYear", "‹", () => SetYear(tableYear - 1), tableYear > 1).AutomationName("前年").ToolTip("前年"),
            Btn("TableThisYear", "今年", () => SetYear(DateTime.Today.Year)),
            Btn("TableNextYear", "来年", () => SetYear(DateTime.Today.Year + 1)),
            Btn("TableFollowingYear", "›", () => SetYear(tableYear + 1), tableYear < 9999).AutomationName("翌年").ToolTip("翌年"));
        return VStack(4, HStack(10,
            Field("TableYear", "対象年（西暦）", tableYearInput, ChangeYear, japanese: false).Width(112),
            VStack(4, Label(YearValid ? JapaneseDateFormatter.FormatEraYear(tableYear) : "", 14, true)
                .AutomationId("TableEra"), shortcuts).VAlign(VerticalAlignment.Bottom)),
            !YearValid ? Label("1〜9999年の西暦を入力してください。", 12).Foreground(Theme.SystemCritical) : null);
    }

    private Element TableFilters()
    {
        Element Filter(string id, string label, LookupKind kind, Guid[]? active, Func<Guid[]?, TableSelectionSpec> set)
        {
            var items = tableLookups.Where(t => t.Kind == kind && (t.IsActive || active?.Contains(t.Id) == true)).ToDictionary(x => x.Id);
            var multiple = active is { Length: > 1 };
            var selected = active is [var single] ? single : Guid.Empty;
            return Choice<Guid>(id, label, (Guid[])[Guid.Empty, .. items.Keys], selected,
                key => key == Guid.Empty ? multiple ? $"指定の{active!.Length}件" : "すべて" : items[key].LabelRaw,
                key => SetTargets(set(key == Guid.Empty ? null : [key]))).Width(144);
        }

        return Toolbar(
            Filter("TableDistrict", "地区", LookupKind.District, tableSelection.DistrictIds, ids => tableSelection with { DistrictIds = ids }),
            Filter("TableCategory", "区分", LookupKind.HouseholdCategory, tableSelection.CategoryIds, ids => tableSelection with { CategoryIds = ids }),
            tableSelection.Mode == TableSelectionMode.MemorialYearRule ? Check("TableIncludeUnconfirmed", "要確認の故人も含める",
                tableSelection.IncludeUnconfirmedDates, value => SetTargets(tableSelection with { IncludeUnconfirmedDates = value })) : null,
            Btn("TableAll", "絞り込みを解除", () => SetTargets(tableSelection with { DistrictIds = null, CategoryIds = null }),
                tableSelection.DistrictIds is not null || tableSelection.CategoryIds is not null),
            KeepTargets("この条件を保存"));
    }

    private Element KeepTargets(string label) => Btn("TableKeepTargets", label,
        () => EditTable(tableDraft! with { Definition = Definition with { Selection = tableSelection } }),
        tableSelection != Definition.Selection);

    private void SetTargets(TableSelectionSpec selected)
    {
        if (Busy || tableSelection == selected) return;
        tableSelection = selected;
        if (tableDraft is { Revision: 0 }) tableDraft = tableDraft with { Definition = Definition with { Selection = selected } };
        if (Manual) RefreshPreview();
        else RefreshTable();
        Changed();
    }

    private void SelectEntries(Guid[] ids, bool include)
    {
        if (Busy) return;
        if (Manual)
        {
            var next = TableRoster.Select(ManualIds, ids, include);
            if (!ManualIds.SequenceEqual(next)) SetTargets(tableSelection with { SavedTargetIds = next });
            return;
        }
        if (include) omitted.ExceptWith(ids);
        else omitted.UnionWith(ids);
        RefreshPreview();
        Changed();
    }

    private Element TableRecordList()
    {
        if (!YearValid) return Empty("対象年を入力してください。");
        if (tableReadError.Length != 0)
            return Empty(tableReadError, Btn("TableRetry", "再試行", () => { RefreshTable(); Changed(); }));
        if (tableRoster is not { } roster) return Empty("対象を読み込んでいます。");
        var manual = Manual;
        var ids = manual ? ManualIds : null;
        var selected = ids?.ToHashSet();
        var rows = roster.Filter(tableSearch, selectedOnly, ids, omitted);
        const int pageSize = 40;
        var pages = Math.Max(1, (rows.Length + pageSize - 1) / pageSize);
        tablePage = Math.Min(tablePage, pages - 1);
        var page = rows.Skip(tablePage * pageSize).Take(pageSize).ToArray();
        var entries = new List<Element>();
        string? heading = null;
        foreach (var item in page)
        {
            if (heading != item.Group && item.Group.Length != 0)
                entries.Add(Label(item.Group, 14, true).Foreground(Theme.AccentText).Margin(top: 8));
            heading = item.Group;
            var key = item.Id.ToString("N");
            var included = selected?.Contains(item.Id) ?? !omitted.Contains(item.Id);
            var label = item.Detail.Length == 0 ? item.Name : $"{item.Name}　{item.Detail}";
            var toggle = CheckBox(included, value =>
            {
                if (roster == tableRoster) SelectEntries([item.Id], value);
            }, VStack(1, Label(item.Name, 15, true),
                item.Detail.Length == 0 ? null : Label(item.Detail, 12).Foreground(Theme.SecondaryText)).Margin(0, 3))
                .HAlign(HorizontalAlignment.Stretch).AutomationName(label).AutomationId("TableInclude-" + key)
                .WithKey(key);
            if (manual && selectedOnly && tableSearch.Length == 0)
            {
                var index = Array.IndexOf(ids!, item.Id);
                void Move(int direction)
                {
                    if (ids != ManualIds || Busy) return;
                    var next = ids.ToArray();
                    (next[index], next[index + direction]) = (next[index + direction], next[index]);
                    SetTargets(tableSelection with { SavedTargetIds = next, RowSortOrder = RowSortOrder.ManualOrder });
                }
                entries.Add(Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto], toggle,
                    HStack(4, Btn("TableUp-" + key, "↑", () => Move(-1), index > 0).AutomationName(item.Name + "を上へ"),
                        Btn("TableDown-" + key, "↓", () => Move(1), index + 1 < ids!.Length).AutomationName(item.Name + "を下へ"))
                        .Grid(column: 1)).WithKey(key));
            }
            else entries.Add(toggle);
        }
        void ChangePage(int by) { tablePage += by; Changed(); }
        var results = rows.Length == 0 ? Empty(tableSearch.Length != 0 ? "一致する記録はありません。" :
            selectedOnly ? "「すべて」から選んでください。" : "条件に合う記録はありません。") :
            FormScroll(VStack(4, entries.ToArray()).Margin(right: 8)).WithKey($"Targets-{tablePage}-{selectedOnly}-{tableSearch}");
        var allIds = page.Select(item => item.Id).Distinct().ToArray();
        var selectedCount = allIds.Count(id => selected?.Contains(id) ?? !omitted.Contains(id));
        var scope = pages > 1 ? "このページを" : tableSearch.Length > 0 ? "検索結果を" : "全件";
        return Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            Toolbar(Btn("TableSelectVisible", scope + "選択",
                    () => SelectEntries(allIds, true), selectedCount < allIds.Length).SubtleButton(),
                Btn("TableClearVisible", scope + "解除",
                    () => SelectEntries(allIds, false), selectedCount > 0).SubtleButton(),
                Label($"一覧 {rows.Length:N0}件", 12).AutomationId("TableMatchCount").Foreground(Theme.SecondaryText).Margin(bottom: 6)),
            results.Grid(row: 1),
            Toolbar(pages > 1 ? HStack(6,
                    Btn("TableRowsPrevious", "‹", () => ChangePage(-1), tablePage > 0).AutomationName("前の一覧"),
                    Label($"{tablePage + 1} / {pages}").VAlign(VerticalAlignment.Center),
                    Btn("TableRowsNext", "›", () => ChangePage(1), tablePage + 1 < pages).AutomationName("次の一覧")) : null,
                manual && tableDraft!.Revision > 0 ? KeepTargets("この人選を保存") : null).Grid(row: 2));
    }
}
