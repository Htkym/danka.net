using Danka.NET.Application.Ledger;
using Danka.NET.Application.Settings;
using static Danka.NET.UI.WinUI.RosterDraft;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private static string Title(RosterDraft draft) => draft switch
    {
        Family family => family.Revision == 0 ? "新しい世帯" : family.Value.Input.DisplayNameRaw,
        Member person => person.Revision == 0 ? "新しい人物" : NamePairText.Format(person.Value),
        _ => throw new ArgumentOutOfRangeException(nameof(draft))
    };

    protected override Element View()
    {
        if (!loaded) return Error.Length == 0 ? Label("読み込み中") :
            Empty("名簿を開けませんでした。", Btn("RetryRoster", "再試行", () => Run(LoadAsync)));
        if (importing) return ImportView();
        if (tree is { } shown) return TreeView(shown);
        var member = filter.People;
        var toolbar = Toolbar(
            RosterTabs(),
            Search("RosterSearch", filter.Text, text => FilterBy(filter with { Text = text }), member ? "氏名・戒名（法名）・読み・別名" : "世帯名・代表者・よみ・住所・電話番号"),
            !member ? Lookup("DistrictFilter", "地区", LookupKind.District, filter.District,
                id => FilterBy(filter with { District = id }), true).Width(132) : null,
            !member ? Lookup("CategoryFilter", "区分", LookupKind.HouseholdCategory, filter.Category,
                id => FilterBy(filter with { Category = id }), true).Width(132) : null,
            Allowed(Permission.DeleteOrRestore) ? ToggleButton("ごみ箱", filter.Trash,
                trash => Navigate(async ct => { await ReadListAsync(filter with { Trash = trash }, ct); Select(null); }))
                .AutomationId("RosterTrash").AutomationName("ごみ箱") : null,
            !member ? Choice("GroupBy", "グループ", new[] { 0, 1, 2 }, grouping,
                i => i switch { 1 => "地区ごと", 2 => "区分ごと", _ => "グループなし" },
                i => { grouping = i; Changed(); }).Header("").Width(136) : null,
            !member ? Btn("HouseholdColumnsButton", "列の設定…", () => Run(ConfigureHouseholdColumnsAsync)) : null,
            !member && Allowed(Permission.ManageSettings) ? Btn("ManageDirectory", "地区・区分を管理…",
                () => Close(() => Runtime.Open(Area.Admin, Guid.Empty))) : null,
            Allowed(Permission.PortableExportOrImport) ? Btn("OpenCsvImport", "CSV取込…", () => Close(OpenImport)) : null,
            Allowed(Permission.EditLedger) && !filter.Trash ? Btn(member ? "NewPerson" : "NewHousehold", member ? "人物を追加" : "世帯を追加",
                () => Close(() =>
                {
                    if (member) CreatePerson();
                    else Select(Family.Create());
                }), primary: true) : null);
        var count = member ? people.Count : families.Count;
        var main = count == 0 ? NoRecords() : member ? People() : Families();
        return WithToolbar(toolbar, Split(main, current is null ? null : Editor));
    }

    private Element Editor()
    {
        var draft = current!;
        var action = draft.Deleted ? "復元する" : "ごみ箱に移す";
        var editable = !draft.Deleted && !deleting && Allowed(Permission.EditLedger);
        var body = VStack(16,
            draft is { Revision: > 0, Deleted: false } && !deleting ? Btn("OpenFamilyTree", "家系図を開く", () => OpenTree()) : null,
            draft switch
        {
            Family family => FamilyForm(family, editable),
            Member person => PersonForm(person, editable),
            _ => null
        }, draft.Revision > 0 && Allowed(Permission.DeleteOrRestore) && !Dirty && !AutoSaving ?
            Btn("RosterDeleteRestore", action + "…", () => { deleting = true; Changed(); }) : null).WithKey(draft.Id.ToString());
        return Detail(Title(draft), body, Escape, deleting ? action : draft.Revision == 0 ? "登録する" : "保存",
            deleting ? Badge(action, true) : parent is { } id ? Btn("BackToHousehold", $"‹　{names[id]}", Escape).SubtleButton() : null);
    }

    private void FilterBy(Filter next) => Run(ct => ReadListAsync(next, ct));

    private Element NoRecords()
    {
        if (filter.Text.Length > 0 || filter.District.HasValue || filter.Category.HasValue)
            return Empty("条件に合う記録がありません。", Btn("ClearRosterFilters", "条件をクリア", () => FilterBy(new(filter.People, Trash: filter.Trash))));
        return Empty(filter.Trash ? "ごみ箱は空です。" : filter.People ? "人物の登録はまだありません。" :
            Allowed(Permission.EditLedger) ? "「世帯を追加」から代表者と家族を一緒に登録できます。" : "世帯の登録はまだありません。");
    }

    private Element Lookup(string id, string label, LookupKind kind, Guid? selected, Action<Guid?> change, bool all = false, bool enabled = true)
    {
        LookupOption?[] options = [null, .. lookups.Where(x => x.Kind == kind && (all || x.IsActive || x.Id == selected))];
        return Choice(id, label, options, options.FirstOrDefault(x => x?.Id == selected),
            x => x == null ? all ? label + "：すべて" : "未指定" : x.LabelRaw + (x.IsActive ? "" : "（無効）"),
            x => change(x?.Id), enabled).Header(all ? "" : label);
    }

    private string LookupName(Guid? id) => lookups.FirstOrDefault(x => x.Id == id)?.LabelRaw ?? "未指定";

    private Element Families()
    {
        if (grouping == 0) return HouseholdTable("HouseholdsGrid", families);
        var groups = families.GroupBy(f => grouping == 1 ? f.DistrictId : f.CategoryId)
            .OrderBy(g => LookupName(g.Key)).ToArray();
        return RecordTable("HouseholdGroups", groups, group => group.Key?.ToString() ?? "none",
            group => FilterBy(grouping == 1 ? filter with { District = group.Key } : filter with { Category = group.Key }),
            group => HouseholdTable("Group" + group.Key, group.ToArray()).Height(Math.Min(320, 56 + group.Count() * 40)),
            (grouping == 1 ? "地区" : "区分", 200, group => LookupName(group.Key)), ("世帯数", 120, group => group.Count()));
    }

    private Element HouseholdTable(string id, IReadOnlyList<HouseholdListRow> rows) =>
        RecordTable(id, rows, h => h.Id.ToString("N"), h =>
        {
            if (h.Id != current?.Id) Navigate(async ct =>
            {
                await RefreshListAsync(ct);
                await FamilyByIdAsync(h.Id, ct, h.IsDeleted);
            });
        }, filter.Trash ? null : h => Component<RelatedRows, RelatedProps>(new(this, h.Id, generation)).WithKey(h.Id.ToString()),
        TableLayoutResolver.Resolve(HouseholdColumns(), Runtime.Preferences.Table("HouseholdsGrid")));

    private TableColumnDef<HouseholdListRow>[] HouseholdColumns() =>
    [
        new("DisplayName", "世帯名", 180, h => h.DisplayNameRaw),
        new("RepresentativeName", "代表者", 148, h => h.RepresentativeName ?? "—"),
        new("RepresentativeReading", "代表者よみ", 148, h => h.RepresentativeReading ?? "—"),
        new("Address", "住所", 240, h => h.AddressRaw ?? "—"),
        new("Phone", "電話番号", 132, h => h.PhoneRaw ?? "—"),
        new("District", "地区", 108, h => LookupName(h.DistrictId)),
        new("Category", "区分", 108, h => LookupName(h.CategoryId)),
        new("MaintenanceFee", "維持費", 108, h => h.MaintenanceFeeYen is { } fee ? $"{fee:N0}円" : "—", false, h => h.MaintenanceFeeYen),
        new("GraveStatus", "墓の有無", 96, h => DisplayText.Of(h.GraveStatus), false),
        new("BuddhaCount", "仏数", 84, h => h.EffectiveBuddhaCount.ToString(), false, h => h.EffectiveBuddhaCount),
        new("HouseholdCode", "世帯番号", 120, h => h.HouseholdCode, false),
        new("PostalCode", "郵便番号", 104, h => h.PostalCodeRaw, false),
        new("Note", "備考", 200, h => h.NoteRaw?.ReplaceLineEndings(" "), false)
    ];

    private async Task ConfigureHouseholdColumnsAsync(CancellationToken ct)
    {
        const string table = "HouseholdsGrid";
        var result = await Runtime.Interaction.HouseholdColumnsAsync(HouseholdColumns(), Runtime.Preferences.Table(table), ct);
        EnsureActive(ct);
        if (result is { } layout && !Runtime.Preferences.RememberColumnLayout(table, layout.Order, layout.Hidden))
            Error = "列の設定を保存できませんでした。";
    }

    private Element People() => Table("PeopleGrid", people, p => p.Id.ToString("N"), p =>
    {
        if (p.Id == current?.Id) return;
        Navigate(async ct =>
        {
            await RefreshListAsync(ct);
            await OpenPersonAsync(p.Id, null, ct, deleted: p.IsDeleted);
        });
    }, ("氏名", 156, p => p.NameRaw), ("戒名・法名", 184, p => p.DharmaNameRaw),
       ("読み", 148, p => p.ReadingRaw), ("戒名・法名の読み", 160, p => p.DharmaReadingRaw),
       ("区分", 96, p => p.IsDeceased ? "過去帳" : "存命"), ("所属世帯", 156, p => p.Households),
       ("生年月日", 152, p => p.BirthDateRaw), ("電話番号", 148, p => p.PhoneRaw), ("住所", 256, p => p.AddressRaw),
       ("別名", 136, p => p.Aliases));

    private sealed record RelatedProps(RosterWorkspace Owner, Guid Id, int Generation);
    private sealed class RelatedRows : Component<RelatedProps>
    {
        public override Element Render()
        {
            var (result, setResult) = UseState<Relations?>(null);
            var (error, setError) = UseState("");
            UseEffect(() =>
            {
                var stop = new CancellationTokenSource();
                var token = stop.Token;
                async Task ReadAsync()
                {
                    try
                    {
                        var related = await Props.Owner.RelatedAsync(Props.Id, token);
                        if (!token.IsCancellationRequested) setResult(related);
                    }
                    catch (Exception ex) { if (!token.IsCancellationRequested) setError(ErrorMessage(ex)); }
                }
                _ = ReadAsync();
                return () => { stop.Cancel(); stop.Dispose(); };
            }, Props.Id, Props.Generation);
            return result is null ? Label(error.Length > 0 ? error : "読み込み中") : Props.Owner.Links(Props.Id, result, true);
        }
    }

    private Element Links(Guid id, Relations related, bool inline)
    {
        var links = new List<Element>();
        var prefix = (inline ? "Row" : "Detail") + id.ToString("N");
        foreach (var p in related.People)
        {
            var relation = string.IsNullOrWhiteSpace(p.RelationshipRaw) ? "" : $"（{p.RelationshipRaw}）";
            var text = $"家族　{NamePairText.Format(p.NameRaw, p.DharmaNameRaw)}{relation}";
            links.Add(Btn(prefix + "Member" + p.Id, text, () => Navigate(ct => OpenPersonAsync(p.Id, id, ct)))
                .ToolTip(text).WithKey(p.Id.ToString()));
        }
        foreach (var d in related.Deceased)
        {
            var text = $"過去帳　{NamePairText.Format(d.SecularNameRaw, d.DharmaNameRaw)}";
            links.Add(Btn(prefix + "Deceased" + d.Id, text, () => Close(() => Runtime.Open(Area.Memorial, d.Id)))
                .ToolTip(text).WithKey(d.Id.ToString()));
        }
        foreach (var b in related.Spaces)
            links.Add(Btn(prefix + "Space" + b.Id, $"墓所　{b.Input.CodeRaw}", () => Close(() => Runtime.Open(Area.Burial, b.Id))).WithKey(b.Id.ToString()));
        return links.Count == 0 ? Label("関連する記録はありません。", 12) : Toolbar(links.ToArray());
    }
}
