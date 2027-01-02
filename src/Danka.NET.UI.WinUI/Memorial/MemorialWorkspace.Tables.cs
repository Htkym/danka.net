using Danka.NET.Application.Common;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Settings;
using Danka.NET.Application.Tables;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Tables;
using Danka.NET.Infrastructure.Pdf;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private IReadOnlyList<TableTemplateDetails> templates = [];
    private IReadOnlyList<LookupOption> tableLookups = [];
    private IReadOnlyList<string> tableFonts = [];
    private TableTemplateDetails? tableDraft;
    private TableTemplateDetails? savedTable;
    private TableSelectionSpec tableSelection = null!;
    private int tableYear = DateTime.Today.Year;
    private string tableYearInput = "";
    private int tableStep;
    private bool fullPreview;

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
        if (targetYear.HasValue) OpenTable(items.First(x => x.BuiltInKey == "nenkaibyou"));
    }

    private void OpenTable(TableTemplateDetails draft, int step = 0)
    {
        ResetAutoSave();
        savedTable = draft.Revision > 0 ? draft : null;
        tableDraft = draft;
        tableStep = step;
        fullPreview = false;
        tableYearInput = tableYear.ToString();
        tableSelection = draft.Definition.Selection;
        tableSearch = "";
        selectedOnly = false;
        RefreshTable();
    }

    private void NewTable(TableTemplateDetails? source)
    {
        var name = source is null ? "" : source.NameRaw + " のコピー";
        var definition = source?.Definition ?? TableTemplates.Default("manual-vertical");
        OpenTable(new(Guid.NewGuid(), 0, name, source?.DescriptionRaw, null,
            templates.Max(x => x.SortOrder) + 1, definition), 1);
        Changed();
    }

    private void ChooseAnotherTable() => Close(ClearTable);

    private void ClearTable()
    {
        StopTableWork();
        tableDraft = savedTable = null;
        tableRoster = null;
        fullPreview = false;
    }

    private void EscapeTable()
    {
        if (fullPreview) { fullPreview = false; Changed(); }
        else if (tableStep != 0) { tableStep = 0; Changed(); }
        else if (tableDraft is not null) ChooseAnotherTable();
    }

    private void DiscardTable()
    {
        if (savedTable is not null) OpenTable(savedTable, tableStep);
        else ClearTable();
    }

    private void EditTable(TableTemplateDetails next, TableSelectionSpec? activeSelection = null)
    {
        if (Busy || section != Section.Tables || tableDraft?.Id != next.Id) return;
        if (tableDraft == next)
        {
            if (activeSelection is not null) SetTargets(activeSelection);
            return;
        }
        var previous = tableDraft.Definition;
        var selectionChanged = previous.Selection != next.Definition.Selection || previous.DataSource != next.Definition.DataSource;
        var reload = previous.Layout.SkipEmptyGroups != next.Definition.Layout.SkipEmptyGroups ||
            previous.Page.NumberStyle != next.Definition.Page.NumberStyle;
        tableDraft = next with { Revision = tableDraft.Revision };
        if (selectionChanged)
        {
            var target = activeSelection ?? next.Definition.Selection;
            var reset = previous.DataSource != next.Definition.DataSource || target.Mode != tableSelection.Mode;
            if (reset)
            {
                selectedOnly = false;
                tableSearch = "";
            }
            tableSelection = target;
            RefreshTable(reset);
        }
        else if (reload) RefreshTable(reset: false);
        else if (previous != next.Definition) RefreshPreview();
        NotifyDraftChanged();
        Changed();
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
                RefreshTable(reset: false);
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
        EnsureActive(ct);
        templates = templates.Where(t => t.Id != id).ToArray();
        Status = "テンプレートを削除しました。";
    });

    private Element Tables()
    {
        if (!Allowed(Permission.ExportLedgerPdf)) return Empty("表の作成と印刷には入力担当または管理者の権限が必要です。");
        if (templates.Count == 0) return Empty("表を読み込んでいます。");
        if (tableDraft is not { } draft) return TableGallery().WithKey("TableGallery");

        var name = string.IsNullOrWhiteSpace(draft.NameRaw) ? "新しい表" : draft.NameRaw;
        var header = Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
            Btn("TableBack", "‹  表を選び直す", ChooseAnotherTable).ToolTip("表の一覧に戻る"),
            Label(name, 19, true).TextTrimming(TextTrimming.CharacterEllipsis).Set(t => t.MaxLines = 1)
                .VAlign(VerticalAlignment.Center).ToolTip(name).Margin(14, 0).Grid(column: 1),
            HStack(8,
                Btn("TableSavePdf", "PDFを保存…", () => OutputTable(print: false), CanOutputTable),
                Btn("TablePrint", "印刷…", () => OutputTable(print: true), CanOutputTable, true)).Grid(column: 2));
        var sidebar = Math.Clamp((Runtime.Window.Content.XamlRoot?.Size.Width ?? 1200) * .33, 360, 472);
        return WithToolbar(header, Grid([GridSize.Px(fullPreview ? 0 : sidebar), GridSize.Star()], [GridSize.Star()],
            fullPreview ? null : TableEditor().Margin(right: 14),
            TablePreviewPane().Grid(column: 1))).WithKey(draft.Id.ToString("N"));
    }

    private Element TableGallery()
    {
        Element Row(TableTemplateDetails template)
        {
            var id = template.BuiltInKey ?? template.Id.ToString("N");
            var (source, selection, layout, page) = template.Definition;
            var (origin, glyph) = selection.Mode switch
            {
                TableSelectionMode.MemorialYearRule => (MemorialText.ListTitle, "\uE787"),
                TableSelectionMode.ManualSelection => ("一覧から選択", "\uE716"),
                _ => source switch
                {
                    TableDataSource.Deceased => ("過去帳", "\uE8A5"),
                    TableDataSource.Person => ("名簿", "\uE716"),
                    _ => ("世帯", "\uE80A")
                }
            };
            var direction = layout.WritingDirection == WritingDirection.Vertical ? "縦書き" : "横書き";
            var paper = $"{page.PaperSize} {(page.Orientation == TableOrientation.Portrait ? "縦" : "横")}";
            var details = $"{origin}　・　{direction}　・　{paper}";
            var content = Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                Icon(FontIcon(glyph, fontSize: 24)).Foreground(Theme.AccentText).VAlign(VerticalAlignment.Center),
                VStack(4, Label(template.NameRaw, 17, true),
                    Label(details, 13).Foreground(Theme.SecondaryText),
                    template.DescriptionRaw is { Length: > 0 } notes ? Label(notes, 13) : null)
                    .Margin(16, 0).Grid(column: 1),
                Icon(FontIcon("\uE76C", fontSize: 14)).VAlign(VerticalAlignment.Center).Grid(column: 2));
            return Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                Button(content, () => { OpenTable(template); Changed(); })
                    .AutomationId("TableSelect-" + id).AutomationName($"{template.NameRaw}　{details}")
                    .HAlign(HorizontalAlignment.Stretch).HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .Padding(16, 12),
                HStack(6, Btn("TableDuplicate-" + id, "複製", () => NewTable(template))
                        .AutomationName(template.NameRaw + "を複製"),
                    template.BuiltInKey is null ? Btn("TableDelete-" + id, "削除", () => DeleteTable(template.Id))
                        .AutomationName(template.NameRaw + "を削除") : null)
                    .VAlign(VerticalAlignment.Center).Grid(column: 1).Margin(left: 12)).WithKey(id);
        }

        return WithToolbar(Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                Label("表を選ぶ", 24, true).VAlign(VerticalAlignment.Center),
                Btn("TableNew", "＋ 新しい表を作る", () => NewTable(null), primary: true).Grid(column: 1)),
            FormScroll(VStack(10, templates.Select(Row).ToArray()).Margin(right: 12))).MaxWidth(960).Margin(12, 14);
    }

    private Element TableEditor()
    {
        var draft = tableDraft!;
        string[] labels = [Definition.DataSource == TableDataSource.Household ? "世帯" : "人選", "条件", "配置", "項目", "用紙"];
        var tabs = Switcher("TableTab", labels, tableStep, index => { tableStep = index; Changed(); });
        var body = tableStep switch
        {
            0 => TableParticipants(),
            1 => FormScroll(TableTargetSettings().Margin(right: 10)),
            2 => FormScroll(TableLayoutSettings().Margin(right: 10)),
            3 => FormScroll(TableSlotSettings().Margin(right: 10)),
            _ => FormScroll(TablePageSettings().Margin(right: 10))
        };
        var footer = !TableDirty && !AutoSaving ? null : AutoSaveActive ? AutoSaveBar() :
            Toolbar(Btn("Save", draft.Revision == 0 ? "表を登録" : "設定を保存", Save, CanSaveTable, true).ToolTip("Ctrl+S"),
                draft.Revision == 0 ? Btn("CancelEdit", "作成をやめる", ChooseAnotherTable) :
                    Btn("CancelEdit", "元に戻す", () => { DiscardTable(); Changed(); }));
        return Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            tabs.Margin(bottom: 12), body.WithKey("TableTabBody" + tableStep).Grid(row: 1),
            footer?.Margin(top: 8).Grid(row: 2));
    }
}
