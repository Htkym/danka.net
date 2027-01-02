using Danka.NET.Application.Tables;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Tables;
using Danka.NET.Infrastructure.Pdf;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private TableTemplateDefinition Definition => tableDraft!.Definition;
    private void EditSelection(TableSelectionSpec value) =>
        EditTable(tableDraft! with { Definition = Definition with { Selection = value } });
    private void EditLayout(TableLayoutSpec value, bool textOnly = false) =>
        EditTable(tableDraft! with { Definition = Definition with { Layout = value } }, textOnly);
    private void EditPage(TablePageSpec value) =>
        EditTable(tableDraft! with { Definition = Definition with { Page = value } });

    private Element TableEditor()
    {
        var draft = tableDraft!;
        string[] steps = ["対象", "構図", "項目", "用紙・書体"];
        var tabs = Toolbar(steps.Select((text, i) => Btn($"TableStep{i}", $"{i + 1} {text}", () =>
        {
            tableStep = i;
            DetailChanged();
        }, primary: tableStep == i)).ToArray());
        var body = tableStep switch
        {
            0 => TableTargetSettings(),
            1 => TableLayoutSettings(),
            2 => TableSlotSettings(),
            _ => TablePageSettings()
        };
        return Detail(draft.Revision == 0 ? "新しいテンプレート" : "テンプレートの設定",
            VStack(12, tabs, body.WithKey($"{draft.Id:N}-{tableStep}")), EscapeTable,
            draft.Revision == 0 ? "登録する" : "保存");
    }

    private Element TableTargetSettings()
    {
        var draft = tableDraft!;
        var source = Definition.DataSource;
        var selection = Definition.Selection;
        var annual = selection.Mode == TableSelectionMode.MemorialYearRule;
        var manual = selection.Mode == TableSelectionMode.ManualSelection;
        var deceased = source == TableDataSource.Deceased;
        var modes = Enum.GetValues<TableSelectionMode>().Where(m => deceased || m != TableSelectionMode.MemorialYearRule).ToArray();
        var grouping = Enum.GetValues<TableGroupBy>().Where(g => g switch
        {
            TableGroupBy.MemorialYear => annual,
            TableGroupBy.DeathMonth => deceased,
            _ => true
        }).ToArray();
        var sorting = Enum.GetValues<RowSortOrder>().Where(s => s switch
        {
            RowSortOrder.DeathMonthDayAsc or RowSortOrder.DeathDateAsc or RowSortOrder.DeathDateDesc => deceased,
            RowSortOrder.ManualOrder => manual,
            _ => true
        }).ToArray();
        return VStack(10,
            Field("TableName", "テンプレート名（必須）", draft.NameRaw,
                value => EditTable(tableDraft! with { NameRaw = value }, true)),
            Field("TableNotes", "用途メモ", draft.DescriptionRaw,
                value => EditTable(tableDraft! with { DescriptionRaw = OptionalText(value) }, true)),
            Pair(Choice("TableSource", "対象", Enum.GetValues<TableDataSource>(), source,
                s => s switch { TableDataSource.Deceased => "過去帳の故人", TableDataSource.Person => "名簿の人物", _ => "世帯" },
                ChangeTableSource),
                Choice("TableMode", "選び方", modes, selection.Mode, mode => mode switch
                {
                    TableSelectionMode.MemorialYearRule => "年忌から選ぶ",
                    TableSelectionMode.RuleFilter => "条件で絞る", _ => "一人ずつ選ぶ"
                }, value => EditSelection(value switch
                {
                    TableSelectionMode.MemorialYearRule => TableTemplates.Default("nenkaibyou").Selection,
                    TableSelectionMode.ManualSelection => new(value, RowSortOrder: RowSortOrder.ManualOrder),
                    _ => new(value, RowSortOrder: deceased ? RowSortOrder.DeathMonthDayAsc : RowSortOrder.KanaAsc)
                }))),
            annual ? AnniversaryChecks(selection) : null,
            annual ? Check("TableUnconfirmed", "要確認の故人も含める", selection.IncludeUnconfirmedDates,
                value => EditSelection(selection with { IncludeUnconfirmedDates = value })) : null,
            !manual && deceased ? Choice<int?>("TableMonth", "命日の月", (int?[])[null, .. Enumerable.Range(1, 12).Select(n => (int?)n)],
                selection.DeathMonthFilter, month => month.HasValue ? $"{month}月" : "すべて",
                value => EditSelection(selection with { DeathMonthFilter = value })) : null,
            !manual ? Choice<GraveStatus?>("TableGrave", "墓の有無", (GraveStatus?[])[null, GraveStatus.HasGrave, GraveStatus.NoGrave, GraveStatus.Unknown],
                selection.GraveStatusFilter, g => g switch
                {
                    GraveStatus.HasGrave => "あり", GraveStatus.NoGrave => "なし", GraveStatus.Unknown => "未設定", _ => "すべて"
                }, value => EditSelection(selection with { GraveStatusFilter = value })) : null,
            !manual ? TableLookupChecks(LookupKind.District, "地区", selection.DistrictIds,
                ids => EditSelection(selection with { DistrictIds = ids })) : null,
            !manual ? TableLookupChecks(LookupKind.HouseholdCategory, "区分", selection.CategoryIds,
                ids => EditSelection(selection with { CategoryIds = ids })) : null,
            Pair(Choice("TableGroup", "まとめ方", grouping, selection.GroupBy, kind => kind switch
            {
                TableGroupBy.MemorialYear => "年忌ごと", TableGroupBy.DeathMonth => "命日の月ごと", TableGroupBy.District => "地区ごと",
                TableGroupBy.Category => "区分ごと", TableGroupBy.Household => "世帯ごと", _ => "まとめない"
            }, value => EditSelection(selection with { GroupBy = value })),
            Choice("TableGroupOrder", "グループの順", Enum.GetValues<GroupOrder>(), selection.GroupOrder,
                x => x == GroupOrder.Descending ? "大きい順" : "小さい順",
                value => EditSelection(selection with { GroupOrder = value }), selection.GroupBy != TableGroupBy.None)),
            Choice("TableRowOrder", "記録の順", sorting, selection.RowSortOrder, kind => kind switch
            {
                RowSortOrder.DeathMonthDayAsc => "命日の月日順", RowSortOrder.DeathDateAsc => "没年月日の古い順",
                RowSortOrder.DeathDateDesc => "没年月日の新しい順", RowSortOrder.KanaAsc => "読み順",
                RowSortOrder.HouseholdNameAsc => "世帯名順", _ => "選んだ順"
            }, value => EditSelection(selection with { RowSortOrder = value })),
            draft.BuiltInKey is { } key ? Btn("TableReset", "標準設定に戻す", () => Run(async ct =>
            {
                if (!await Runtime.Interaction.ConfirmAsync("標準設定に戻す", "この表の対象・構図・項目・用紙の設定を初期状態に戻します。", ct)) return;
                EnsureActive(ct);
                if (tableDraft?.Id != draft.Id || section != Section.Tables) throw TableChanged();
                tableDraft = tableDraft with { Definition = TableTemplates.Default(key) };
                tableSelection = tableDraft.Definition.Selection;
                RefreshTable();
                NotifyDraftChanged();
            })) : null);
    }

    private void ChangeTableSource(TableDataSource source)
    {
        var preset = TableTemplates.Default(source switch
        {
            TableDataSource.Person => "manual-vertical", TableDataSource.Household => "household-horizontal", _ => "monthly-memorial-vertical"
        });
        var layout = preset.Layout with { WritingDirection = Definition.Layout.WritingDirection, TitleTemplate = Definition.Layout.TitleTemplate };
        EditTable(tableDraft! with { Definition = preset with { Layout = layout, Page = Definition.Page } });
    }

    private Element AnniversaryChecks(TableSelectionSpec selection)
    {
        var numbers = rules.FirstOrDefault(t => t.Id == selectedRuleId)?.Snapshot.Items.Where(i => i.IsEnabled && i.YearOffset > 0)
            .Select(i => MemorialYearMath.AnniversaryNumber(i.YearOffset, i.Label)).Distinct().Order().ToArray() ?? [];
        var included = selection.IncludedAnniversaryNumbers;
        return VStack(6, Check("TableAllYears", "すべての年忌", included is null,
            all => EditSelection(selection with { IncludedAnniversaryNumbers = all ? null : numbers })),
            Toolbar(numbers.Select(number => Check($"TableYear{number}", MemorialYearMath.DefaultLabel(number),
                (included ?? numbers).Contains(number), value => EditSelection(selection with
                {
                    IncludedAnniversaryNumbers = Toggle(included ?? numbers, number, value)
                }))).ToArray()));
    }

    private Element? TableLookupChecks(LookupKind kind, string title, Guid[]? ids, Action<Guid[]?> change)
    {
        var options = tableLookups.Where(item => item.Kind == kind && (item.IsActive || ids?.Contains(item.Id) == true)).ToArray();
        if (options.Length == 0) return null;
        var all = options.Select(o => o.Id).ToArray();
        return VStack(4, Check($"TableAll{kind}", "すべての" + title, ids is null, selected => change(selected ? null : all)),
            ids is null ? null : Toolbar(options.Select(item => Check($"TableLookup-{item.Id:N}", item.LabelRaw, ids.Contains(item.Id),
                selected => change(Toggle(ids, item.Id, selected)), ids.Length > 1 || !ids.Contains(item.Id))).ToArray()));
    }

    private static T[] Toggle<T>(T[] values, T item, bool add) =>
        add ? [.. values, item] : values.Where(x => !EqualityComparer<T>.Default.Equals(x, item)).ToArray();

    private Element TableLayoutSettings()
    {
        var layout = Definition.Layout;
        var bands = layout.LayoutStyle == TableLayoutStyle.TwoBandVerticalColumns;
        return VStack(10,
            Label("表の向き", 14, true),
            Switcher("TableWriting", ["縦書き", "横書き"], (int)layout.WritingDirection, i =>
            {
                var currentLayout = Definition.Layout;
                var nextLayout = i == 0 ? currentLayout : StandardGrid(currentLayout);
                EditTable(tableDraft! with { Definition = Definition with
                {
                    Layout = nextLayout with { WritingDirection = (WritingDirection)i },
                    Page = Definition.Page with { NumberStyle = i == 0 ? NumberStyle.Kanji : NumberStyle.Arabic }
                }});
            }),
            Label("構図", 14, true),
            Toolbar(Btn("TableBands", "上下2段", () =>
            {
                TablePlacement[] positions = [TablePlacement.UpperBand, TablePlacement.LowerBandRight, TablePlacement.LowerBandLeft];
                var slots = Definition.Layout.Slots.Select((slot, i) => slot with { Placement = positions[i] }).ToArray();
                EditLayout(Definition.Layout with { LayoutStyle = TableLayoutStyle.TwoBandVerticalColumns,
                    WritingDirection = WritingDirection.Vertical, Slots = slots });
            }, !bands && layout.Slots.Length <= 3, bands),
                Btn("TableGrid", "格子表", () => EditLayout(StandardGrid(Definition.Layout)), bands, !bands)),
            layout.Slots.Length > 3 ? Label("上下2段は項目を3つまでに絞ると選べます。", 12) : null,
            bands ? Choice("TableBandHeight", "上段の高さ", Enumerable.Range(40, 41).ToArray(),
                (int)Math.Round(layout.UpperBandRatio * 100), n => $"{n}％", n => EditLayout(Definition.Layout with { UpperBandRatio = n / 100d })) : null,
            Field("TableTitle", "表題", layout.TitleTemplate, s => EditLayout(Definition.Layout with { TitleTemplate = s }, true)),
            Toolbar(new[] { "{和暦年}", "{西暦年}", "{寺院名}", "{出力日}" }.Select((token, i) => Btn("TableTitleToken" + i, "＋ " + token[1..^1],
                () => EditLayout(Definition.Layout with { TitleTemplate = Definition.Layout.TitleTemplate + token }))).ToArray()),
            Check("TableShowTitle", "表題を載せる", layout.ShowTitleColumnOrHeader, v => EditLayout(Definition.Layout with { ShowTitleColumnOrHeader = v })),
            Check("TableShowGroup", "グループの見出しを載せる", layout.ShowGroupHeader, v => EditLayout(Definition.Layout with { ShowGroupHeader = v })),
            Check("TableShowEmpty", "該当者のいない年忌も載せる", !layout.SkipEmptyGroups, v => EditLayout(Definition.Layout with { SkipEmptyGroups = !v })));
    }

    private static TableLayoutSpec StandardGrid(TableLayoutSpec layout) => layout with
    {
        LayoutStyle = TableLayoutStyle.StandardGrid,
        Slots = layout.Slots.Select(s => s with { Placement = TablePlacement.GridColumn }).ToArray()
    };

    private Element TableSlotSettings()
    {
        var layout = Definition.Layout;
        var slots = layout.Slots;
        var fields = TableTemplates.Fields(Definition.DataSource);
        var bands = layout.LayoutStyle == TableLayoutStyle.TwoBandVerticalColumns;
        void ChangeSlots(TableSlotSpec[] values, bool textOnly = false) => EditLayout(Definition.Layout with { Slots = values }, textOnly);

        Element Slot(int index)
        {
            var slot = slots[index];
            var id = "TableSlot" + index;
            void Edit(Func<TableSlotSpec, TableSlotSpec> change, bool textOnly = false)
            {
                var next = Definition.Layout.Slots.ToArray();
                next[index] = change(next[index]);
                ChangeSlots(next, textOnly);
            }
            void Move(int delta)
            {
                var next = Definition.Layout.Slots.ToArray();
                var other = index + delta;
                (next[index], next[other]) = (next[other] with { Placement = next[index].Placement },
                    next[index] with { Placement = next[other].Placement });
                ChangeSlots(next);
            }
            var position = slot.Placement switch
            {
                TablePlacement.UpperBand => "上段", TablePlacement.LowerBandRight => "下段・右",
                TablePlacement.LowerBandLeft => "下段・左", _ => $"{index + 1}列目"
            };
            return Border(VStack(8,
                bands ? Choice(id, position, fields, slot.FieldKind, TableTemplates.Header,
                    kind => Edit(s => s with { FieldKind = kind })) : Label(position + "　" + TableTemplates.Header(slot.FieldKind), 15, true),
                Toolbar(Btn(id + "Up", "↑ 上へ", () => Move(-1), index > 0),
                    Btn(id + "Down", "↓ 下へ", () => Move(1), index + 1 < slots.Length),
                    Btn(id + "Remove", "外す", () => ChangeSlots(slots.Where((_, i) => i != index).ToArray()),
                        slots.Length > 1 && slot.Placement != TablePlacement.UpperBand)),
                !bands ? Field(id + "Header", "見出し", slot.CustomHeader,
                    text => Edit(s => s with { CustomHeader = OptionalText(text) }, true)) : null,
                Toolbar(Choice(id + "Scale", "文字の大きさ", Enum.GetValues<FontScale>(), slot.FontScale,
                    s => s switch { FontScale.Large => "大", FontScale.Small => "小", _ => "中" },
                    scale => Edit(s => s with { FontScale = scale })).Width(108),
                    !bands ? Choice<double>(id + "Weight", "列幅の比率", (double[])[0.5, 1, 1.5, 2, 3, 4], slot.WidthWeight,
                        n => $"{n}倍", n => Edit(s => s with { WidthWeight = n })).Width(112) : null,
                    Check(id + "Bold", "太字", slot.Bold, bold => Edit(s => s with { Bold = bold })))))
                .Background(Theme.CardBackground).Padding(10).CornerRadius(6).WithKey(id);
        }

        Element AddPosition(TablePlacement position, string label)
        {
            return Btn("TableAdd" + position, label, () => ChangeSlots([.. slots, new(fields[0], position)]),
                !slots.Any(x => x.Placement == position));
        }

        Element FieldCheck(TableFieldKind field)
        {
            var present = slots.Any(s => s.FieldKind == field);
            return Check("TableField" + field, TableTemplates.Header(field), present,
                value => ChangeSlots(value ? [..slots, new(field)] : slots.Where(s => s.FieldKind != field).ToArray()),
                present ? slots.Any(s => s.FieldKind != field) : slots.Length < 12);
        }

        return VStack(8,
            bands ? Toolbar(AddPosition(TablePlacement.LowerBandRight, "＋ 下段・右"), AddPosition(TablePlacement.LowerBandLeft, "＋ 下段・左"))
                : Toolbar(fields.Select(FieldCheck).ToArray()),
            VStack(8, Enumerable.Range(0, slots.Length).Select(Slot).ToArray()));
    }

    private Element TableFontBar(string prefix)
    {
        var page = Definition.Page;
        var fonts = new List<string?> { null };
        if (page.FontFamilyName is { } requested && !tableFonts.Contains(requested)) fonts.Add(requested);
        fonts.AddRange(tableFonts);
        var automatic = SystemFontCatalog.ResolveFamily(null, page.FallbackFontStyle);
        var actual = page.FontFamilyName is null ? automatic : SystemFontCatalog.ResolveFamily(page.FontFamilyName, page.FallbackFontStyle);
        var year = tableSelection.Mode == TableSelectionMode.MemorialYearRule
            ? JapaneseDateFormatter.FormatEraYear(tableYear, page.NumberStyle == NumberStyle.Kanji) + " 年回表　" : "";
        var sample = Label($"書体見本　{year}香月妙容大姉　二月六日", 19).AutomationId(prefix + "Sample");
        return VStack(4,
            Toolbar(Choice(prefix + "Font", "書体（フォント）", fonts, page.FontFamilyName, s => s ?? $"自動（{automatic ?? "標準書体"}）",
                    value => EditPage(Definition.Page with { FontFamilyName = value })).Width(220),
                Btn(prefix + "RefreshFonts", "PCのフォントを再読込", () => Run(async ct =>
                {
                    var id = tableDraft!.Id;
                    var refreshed = await Task.Run(SystemFontCatalog.Refresh, ct);
                    EnsureActive(ct);
                    if (section == Section.Tables && tableDraft?.Id == id) tableFonts = refreshed;
                }))),
            actual is null ? sample : sample.FontFamily(actual),
            page.FontFamilyName is { } missing && missing != actual
                ? Label($"このパソコンには「{missing}」がないため、「{actual ?? "標準書体"}」で表示しています。", 12) : null);
    }

    private Element TablePageSettings()
    {
        var page = Definition.Page;
        var wall = page.PaginationMode == PaginationMode.ContinuousWallScroll;
        return VStack(10,
            Pair(Choice("TablePaper", "用紙", Enum.GetValues<TablePaperSize>(), page.PaperSize, p => p.ToString(),
                    p => EditPage(page with { PaperSize = p })),
                Choice("TableOrientation", "用紙の向き", Enum.GetValues<TableOrientation>(), page.Orientation,
                    v => v == TableOrientation.Landscape ? "横向き" : "縦向き", v => EditPage(page with { Orientation = v }))),
            TableFontBar("TableEditor"),
            Choice("TableFallback", "書体がないときの代替", Enum.GetValues<FallbackFontStyle>(), page.FallbackFontStyle,
                s => s switch { FallbackFontStyle.Mincho => "明朝体", FallbackFontStyle.Brush => "行書体・楷書体・毛筆", _ => "ゴシック体" },
                value => EditPage(page with { FallbackFontStyle = value })),
            Pair(Choice("TableNumbers", "数字", Enum.GetValues<NumberStyle>(), page.NumberStyle,
                    style => style == NumberStyle.Kanji ? "漢数字" : "算用数字", v => EditPage(page with { NumberStyle = v })),
                Choice("TableBorder", "罫線", Enum.GetValues<BorderStyle>(), page.BorderStyle,
                    style => style switch { BorderStyle.DoubleRule => "二重線", BorderStyle.SingleRule => "単線", _ => "最小限" },
                    v => EditPage(page with { BorderStyle = v }))),
            Check("TableBoldHeading", "表題と見出しを太字にする", page.BoldHeadings, v => EditPage(page with { BoldHeadings = v })),
            Definition.Layout.WritingDirection == WritingDirection.Vertical
                ? Choice("TableColumns", "1ページあたりの列数", Enumerable.Range(4, 13).ToArray(), page.ColumnsPerPage,
                    n => $"{n}列", n => EditPage(page with { ColumnsPerPage = n })) : null,
            Choice("TablePagination", "複数ページの印刷", Enum.GetValues<PaginationMode>(), page.PaginationMode,
                v => v == PaginationMode.ContinuousWallScroll ? "掲示用に横につなぐ" : "各ページに見出しを載せる",
                v => EditPage(page with { PaginationMode = v })),
            wall ? Check("TablePasteGuide", "貼り合わせの目印を付ける", page.ShowPasteGuide, v => EditPage(page with { ShowPasteGuide = v })) : null);
    }
}
