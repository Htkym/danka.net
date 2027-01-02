using Danka.NET.Application.Common;
using Danka.NET.Application.Settings;
using Danka.NET.Application.Tables;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Tables;
using Danka.NET.Infrastructure.Pdf;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private IReadOnlyList<TableTemplateDetails> templates = [];
    private IReadOnlyList<LookupOption> tableLookups = [];
    private IReadOnlyList<string> tableFonts = [];
    private TableTemplateDetails? tableDraft;
    private TableTemplateDetails? savedTable;
    private TableSelectionSpec tableSelection = null!;
    private TablePdf? tableRows;
    private readonly HashSet<Guid> omitted = [];
    private CancellationTokenSource? readingTable;
    private string tableReadError = "";
    private int tableYear = DateTime.Today.Year;
    private string tableYearInput = "";
    private int tablePage, tableStep;
    private bool editingTable;

    private bool TableDirty => tableDraft != savedTable;
    private bool CanSaveTable => TableDirty && Allowed(Permission.EditLedger) &&
        tableDraft is { NameRaw.Length: <= 128, DescriptionRaw: not { Length: > 512 } } && !string.IsNullOrWhiteSpace(tableDraft.NameRaw);
    private object? TableAutoSaveTarget => tableDraft is { Revision: > 0 } draft ? draft.Id : null;

    private async Task ReadTablesAsync(int? targetYear, CancellationToken ct)
    {
        if (!Allowed(Permission.ExportLedgerPdf)) return;
        var items = await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(new GetTableTemplates(), token), ct);
        var settings = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetDirectorySettings(), token), ct);
        var fonts = await Task.Run(() => SystemFontCatalog.Families, ct);
        EnsureActive(ct);
        tableLookups = settings.Lookups;
        tableFonts = fonts;
        templates = items;
        tableYear = targetYear ?? tableYear;
        var selected = targetYear is null ? items.FirstOrDefault(x => x.Id == tableDraft?.Id) : null;
        OpenTable(selected ?? items.First(x => x.BuiltInKey == "nenkaibyou"));
    }

    private void OpenTable(TableTemplateDetails draft, bool edit = false)
    {
        ResetAutoSave();
        savedTable = draft.Revision > 0 ? draft : null;
        tableDraft = draft;
        editingTable = edit;
        tableStep = 0;
        tableYearInput = tableYear.ToString();
        tableSelection = draft.Definition.Selection;
        RefreshTable();
    }

    private void NewTable(TableTemplateDetails? from)
    {
        Close(() =>
        {
            var source = templates.FirstOrDefault(x => x.Id == from?.Id);
            var name = source is null ? "" : source.NameRaw + " のコピー";
            var definition = source?.Definition ?? TableTemplates.Default("manual-vertical");
            OpenTable(new(Guid.NewGuid(), 0, name, source?.DescriptionRaw, null,
                templates.Max(x => x.SortOrder) + 1, definition), true);
        });
    }

    private void SelectTable(Guid id, bool edit)
    {
        if (tableDraft?.Id == id && edit)
        {
            editingTable = true;
            Changed();
            return;
        }
        Close(() => OpenTable(templates.First(t => t.Id == id), edit));
    }

    private void EscapeTable()
    {
        if (editingTable) Close(() => editingTable = false);
    }

    private void DiscardTable() => OpenTable(savedTable ?? templates[0], editingTable && savedTable is not null);

    private void EditTable(TableTemplateDetails next, bool textOnly = false)
    {
        if (Busy || section != Section.Tables || tableDraft?.Id != next.Id || tableDraft == next) return;
        var wasDirty = TableDirty;
        var selectionChanged = tableDraft.Definition.Selection != next.Definition.Selection ||
            tableDraft.Definition.DataSource != next.Definition.DataSource;
        var groupingChanged = tableDraft.Definition.Layout.SkipEmptyGroups != next.Definition.Layout.SkipEmptyGroups;
        tableDraft = next with { Revision = tableDraft.Revision };
        NotifyDraftChanged();
        if (selectionChanged) tableSelection = next.Definition.Selection;
        if (selectionChanged || groupingChanged) RefreshTable();
        if (!textOnly) Changed();
        else if (!wasDirty || !AutoSaveActive || !TableDirty) DetailChanged();
    }

    private Func<Guid, CancellationToken, Task<Action>>? CaptureTableAutoSave()
    {
        if (tableDraft is not { } draft || !CanSaveTable) return null;
        TableTemplates.Validate(draft);
        return async (id, ct) =>
        {
            var saved = await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(new SaveTableTemplate(id, draft), token), ct);
            return () =>
            {
                savedTable = draft with { Revision = saved.Revision };
                tableDraft = tableDraft! with { Revision = saved.Revision };
                templates = draft.Revision == 0 ? [.. templates, saved] :
                    templates.Select(t => t.Id == draft.Id ? saved : t).ToArray();
            };
        };
    }

    private async Task SaveTableAsync(CancellationToken ct)
    {
        var snapshot = tableDraft;
        var save = CaptureTableAutoSave() ?? throw new UseCaseException("TABLE_NAME_REQUIRED", "テンプレート名を入力してください。");
        var apply = await save(Operation(snapshot!), ct);
        EnsureActive(ct);
        if (tableDraft != snapshot || section != Section.Tables) throw TableChanged();
        apply();
        Status = "テンプレートを保存しました。";
    }

    private void DeleteTable(Guid id) => Navigate(async ct =>
    {
        var item = templates.Single(t => t.Id == id && t.BuiltInKey is null);
        if (!await Runtime.Interaction.ConfirmAsync("テンプレートを削除", $"「{item.NameRaw}」を削除します。名簿と過去帳の記録は残ります。", ct)) return;
        EnsureActive(ct);
        if (section != Section.Tables || !templates.Contains(item)) throw TableChanged();
        var request = new DeleteTableTemplate(Operation(("DeleteTable", item)), id, item.Revision);
        await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(request, token), ct);
        templates = templates.Where(t => t.Id != id).ToArray();
        if (tableDraft?.Id == id) OpenTable(templates[0]);
        Status = "テンプレートを削除しました。";
    });

    private void RefreshTable()
    {
        readingTable?.Cancel();
        omitted.Clear();
        tablePage = 0;
        tableRows = null;
        tableReadError = "";
        if (tableDraft is not { } draft) return;
        var query = new GetTableRows(draft.Definition with { Selection = tableSelection }, tableYear);
        _ = ReadRowsAsync(query);

        async Task ReadRowsAsync(GetTableRows request)
        {
            using var pending = CancellationTokenSource.CreateLinkedTokenSource(SessionToken);
            readingTable = pending;
            try
            {
                var rows = await Send(Permission.ExportLedgerPdf, (bus, token) => bus.SendAsync(request, token), pending.Token);
                EnsureActive(pending.Token);
                if (readingTable == pending && tableDraft?.Id == draft.Id) tableRows = rows;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (readingTable == pending && !pending.IsCancellationRequested) tableReadError = ErrorMessage(e);
            }
            finally
            {
                if (readingTable == pending)
                {
                    readingTable = null;
                    if (!pending.IsCancellationRequested && section == Section.Tables) Changed();
                }
            }
        }
    }

    private Element Tables()
    {
        if (!Allowed(Permission.ExportLedgerPdf)) return Empty("表の作成と印刷には入力担当または管理者の権限が必要です。");
        if (tableDraft is not { } draft) return Empty("テンプレートを読み込んでいます。");
        var compact = Narrow || editingTable;
        var main = Grid([GridSize.Px(compact ? 0 : 250), GridSize.Star()], [GridSize.Star()],
            compact ? null : WithToolbar(NewTableButton(),
                FormScroll(VStack(10, templates.Select(TemplateCard).ToArray()))).Margin(right: 12),
            TableContents(draft, compact).Grid(column: 1));
        return Split(main, editingTable ? TableEditor : null);
    }

    private Element NewTableButton() => Btn("TableNew", "＋ 新しいテンプレートを作る", () => NewTable(null));

    private Element TemplateCard(TableTemplateDetails item)
    {
        var id = item.BuiltInKey ?? item.Id.ToString("N");
        var selected = tableDraft?.Id == item.Id;
        return Border(VStack(6,
            Btn("TableSelect-" + id, item.NameRaw, () => SelectTable(item.Id, false), primary: selected)
                .HAlign(Microsoft.UI.Xaml.HorizontalAlignment.Stretch).ToolTip(item.NameRaw),
            item.DescriptionRaw is { Length: > 0 } text ? Label(text, 12).Foreground(Theme.SecondaryText) : null,
            TemplateActions(item))).Background(Theme.CardBackground).CornerRadius(8).Padding(8).WithKey(id);
    }

    private Element TemplateActions(TableTemplateDetails item)
    {
        var id = item.BuiltInKey ?? item.Id.ToString("N");
        return Toolbar(Btn("TableEdit-" + id, "設定を編集", () => SelectTable(item.Id, true)),
            Btn("TableDuplicate-" + id, "複製", () => NewTable(item)),
            item.BuiltInKey is null ? Btn("TableDelete-" + id, "削除", () => DeleteTable(item.Id)) : null);
    }

    private Element TableContents(TableTemplateDetails draft, bool compact)
    {
        var annual = tableSelection.Mode == TableSelectionMode.MemorialYearRule;
        var manual = tableSelection.Mode == TableSelectionMode.ManualSelection;
        var count = tableRows?.Groups.Sum(g => g.Rows.Count(row => !omitted.Contains(row.Id))) ?? 0;
        var emptyHeaders = draft.Definition.Layout is { SkipEmptyGroups: false, ShowGroupHeader: true } &&
            tableRows?.Groups.Any(g => g.Title.Length != 0) == true;
        var canOutput = (count > 0 || emptyHeaders) && (!annual || tableYearInput == tableYear.ToString());
        var options = VStack(8,
            compact && !editingTable ? Toolbar(
                Choice("TableSelect", "テンプレート", templates, savedTable!, x => x.NameRaw, x => SelectTable(x.Id, false)).Width(248),
                TemplateActions(draft), NewTableButton()) : Label(draft.NameRaw, 20, true),
            annual ? TableYearBar() : null,
            manual ? AddTablePerson(draft.Definition.DataSource) : TableFilters(),
            TableFontBar("Table"),
            !editingTable && (AutoSaveActive || TableDirty) ? AutoSaveActive ? AutoSaveBar() :
                Toolbar(Btn("Save", "保存", Save, CanSaveTable, true), Btn("CancelEdit", "元に戻す", DiscardTable)) : null);
        var actions = Toolbar(Label($"出力する記録　{count:N0}件", 14, true),
            Btn("TablePreview", "印刷プレビュー…", () => OutputTable(TableOutput.Preview), canOutput, true),
            Btn("TableSavePdf", "PDFを保存…", () => OutputTable(TableOutput.Save), canOutput),
            Btn("TablePrint", "このまま印刷…", () => OutputTable(TableOutput.Print), canOutput));
        return Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            options.Margin(bottom: 8), TableRecordList(manual).Grid(row: 1), actions.Grid(row: 2).Margin(top: 8));
    }

    private Element TableYearBar()
    {
        void SetYear(int target)
        {
            if (target is < 1 or > 9999) { Error = "対象年は1年から9999年までの西暦で入力してください。"; Changed(); return; }
            Error = "";
            tableYearInput = target.ToString();
            tableYear = target;
            RefreshTable();
            Changed();
        }

        return Toolbar(Field("TableYear", "対象年（西暦）", tableYearInput, x => { tableYearInput = x; Changed(); }, japanese: false).Width(120),
            Btn("TableApplyYear", "表示", () => SetYear(NumericInput.TryParse(tableYearInput, out var n) ? n : 0)),
            Label(JapaneseDateFormatter.FormatEraYear(tableYear), 16, true),
            Btn("TablePreviousYear", "◀ 前年", () => SetYear(tableYear - 1), tableYear > 1),
            Btn("TableThisYear", "今年", () => SetYear(DateTime.Today.Year)),
            Btn("TableNextYear", "来年", () => SetYear(DateTime.Today.Year + 1)),
            Btn("TableFollowingYear", "翌年 ▶", () => SetYear(tableYear + 1), tableYear < 9999));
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

    private Element KeepTargets(string label) => Btn("TableKeepTargets", label, () => EditSelection(tableSelection),
        tableSelection != tableDraft!.Definition.Selection);

    private void SetTargets(TableSelectionSpec selected)
    {
        tableSelection = selected;
        RefreshTable();
        Changed();
    }

    private Element AddTablePerson(TableDataSource source)
    {
        var (type, label) = source switch
        {
            TableDataSource.Deceased => (LookupKindTarget.Deceased, "故人"),
            TableDataSource.Person => (LookupKindTarget.Person, "人物"),
            _ => (LookupKindTarget.Household, "世帯")
        };
        var draftId = tableDraft!.Id;
        return Toolbar(EntityLookupPicker("TableAdd", $"＋ {label}を追加", type, hit =>
        {
            var ids = tableSelection.SavedTargetIds ?? [];
            if (Busy || section != Section.Tables || ids.Contains(hit.Id) || tableDraft?.Id != draftId ||
                tableDraft.Definition.DataSource != source || tableSelection.Mode != TableSelectionMode.ManualSelection) return;
            SetTargets(tableSelection with { SavedTargetIds = [..ids, hit.Id] });
        }, includes: id => tableSelection.SavedTargetIds?.Contains(id) == true)
            .Width(280).WithKey($"TableAdd-{draftId:N}"), KeepTargets("この人選を保存"));
    }

    private Element TableRecordList(bool manual)
    {
        if (tableReadError.Length != 0) return Empty(tableReadError, Btn("TableRetry", "再試行", () => { RefreshTable(); Changed(); }));
        if (tableRows is null) return Empty("対象を読み込んでいます。");
        var ids = tableSelection.SavedTargetIds ?? [];
        if (tableRows.RowCount == 0 && (!manual || ids.Length == 0))
            return Empty(manual ? "名前を検索して、表に載せる記録を追加してください。" : "対象の記録はありません。");
        const int pageSize = 40;
        var total = manual ? ids.Length : tableRows.RowCount;
        var pages = (total + pageSize - 1) / pageSize;
        var start = tablePage * pageSize;
        var entries = new List<Element>();
        if (manual)
        {
            var names = tableRows.Groups.SelectMany(g => g.Rows).DistinctBy(r => r.Id).ToDictionary(r => r.Id, r => r.Name);
            for (var i = start; i < Math.Min(start + pageSize, total); i++)
            {
                var index = i;
                var id = ids[i];
                var name = names.GetValueOrDefault(id, "表示できない記録");
                void Move(int direction)
                {
                    var next = ids.ToArray();
                    (next[index], next[index + direction]) = (ids[index + direction], ids[index]);
                    SetTargets(tableSelection with { SavedTargetIds = next, RowSortOrder = RowSortOrder.ManualOrder });
                }
                entries.Add(Toolbar(Label($"{i + 1}　{name}"),
                    Btn($"TableUp-{id:N}", "↑ 上へ", () => Move(-1), i > 0),
                    Btn($"TableDown-{id:N}", "↓ 下へ", () => Move(1), i + 1 < total),
                    Btn($"TableRemove-{id:N}", "外す", () => SetTargets(tableSelection with { SavedTargetIds = ids.Where(x => x != id).ToArray() })))
                    .WithKey(id.ToString("N")));
            }
        }
        else
        {
            var offset = 0;
            foreach (var group in tableRows.Groups)
            {
                var first = Math.Max(0, start - offset);
                var end = Math.Min(group.Rows.Count, start + pageSize - offset);
                if (first < end && group.Title.Length > 0)
                {
                    var subtitle = group.Subtitle.Length == 0 ? "" : $"（{group.Subtitle}没）";
                    var unit = tableDraft!.Definition.DataSource == TableDataSource.Household ? "世帯" : "名";
                    entries.Add(Label($"{group.Title}{subtitle}　{group.Rows.Count:N0}{unit}", 16, true).Margin(top: 6));
                }
                for (var i = first; i < end; i++)
                {
                    var row = group.Rows[i];
                    entries.Add(Check($"TableInclude-{offset + i}", row.Name, !omitted.Contains(row.Id), include =>
                    {
                        if (include) omitted.Remove(row.Id); else omitted.Add(row.Id);
                        Changed();
                    }));
                }
                offset += group.Rows.Count;
                if (offset >= start + pageSize) break;
            }
        }
        var body = FormScroll(VStack(6, entries.ToArray())).WithKey($"Targets{tablePage}");
        return pages <= 1 ? body : WithToolbar(Toolbar(
            Btn("TableRowsPrevious", "◀ 前へ", () => { tablePage--; Changed(); }, tablePage > 0),
            Label($"{tablePage + 1} / {pages}"),
            Btn("TableRowsNext", "次へ ▶", () => { tablePage++; Changed(); }, tablePage + 1 < pages)), body);
    }
}
