using Danka.NET.Application.Ledger;
using Danka.NET.Application.Settings;
using static Danka.NET.UI.WinUI.RosterDraft;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private static string Title(RosterDraft draft) => draft switch
    {
        Family family => family.Revision == 0 ? "新しい世帯" : family.Value.Input.DisplayNameRaw,
        Member person => person.Revision == 0 ? "新しい人物" : person.Value.Input.NameRaw,
        _ => throw new ArgumentOutOfRangeException(nameof(draft))
    };

    protected override Element View()
    {
        if (!loaded) return Error.Length == 0 ? Label("読み込み中") :
            Empty("名簿を開けませんでした。", Btn("RetryRoster", "再試行", () => Run(LoadAsync)));
        var member = filter.People;
        var toolbar = Toolbar(
            Search("RosterSearch", filter.Text, text => FilterBy(filter with { Text = text }), member ? "氏名・読み・別名" : "世帯名・読み"),
            !member ? Lookup("DistrictFilter", "地区", LookupKind.District, filter.District,
                id => FilterBy(filter with { District = id }), true).Width(128) : null,
            !member ? Lookup("CategoryFilter", "区分", LookupKind.HouseholdCategory, filter.Category,
                id => FilterBy(filter with { Category = id }), true).Width(128) : null,
            Allowed(Permission.DeleteOrRestore) ? ToggleButton("ごみ箱", filter.Trash,
                trash => Navigate(async ct => { await ReadListAsync(filter with { Trash = trash }, ct); Select(null); }))
                .AutomationId("RosterTrash").AutomationName("ごみ箱") : null,
            !member ? Choice("GroupBy", "グループ", new[] { "なし", "地区", "区分" }, new[] { "なし", "地区", "区分" }[grouping],
                s => s, s => { grouping = s == "地区" ? 1 : s == "区分" ? 2 : 0; Changed(); }).Width(112) : null,
            Allowed(Permission.EditLedger) && !filter.Trash ? Btn(member ? "NewPerson" : "NewHousehold", member ? "人物を追加" : "世帯を追加",
                () => Close(() =>
                {
                    if (member) CreatePerson();
                    else Select(new Family(new(Guid.NewGuid(), 0, new(""), false, null)));
                }), primary: true) : null);
        var count = member ? people.Count : families.Count;
        var main = Grid([GridSize.Star()], [GridSize.Auto, GridSize.Auto, GridSize.Star()],
            Toolbar(Switcher("RosterView", ["世帯ツリー", "全人物"], member ? 1 : 0,
                i => Navigate(async ct => { await ReadListAsync(new(People: i == 1), ct); Select(null); })),
                Label($"{count:N0} 件", 12)),
            toolbar.Grid(row: 1).Margin(0, 8, 0, 12),
            (count == 0 ? NoRecords() : member ? People() : Families()).Grid(row: 2));
        if (current is not { } draft) return Split(main, null, null, Escape);
        var action = draft.Deleted ? "復元する" : "ごみ箱に移す";
        var editable = !draft.Deleted && !deleting && Allowed(Permission.EditLedger);
        var body = VStack(16, draft switch
        {
            Family family => FamilyForm(family, editable),
            Member person => PersonForm(person, editable),
            _ => null
        }, draft.Revision > 0 && Allowed(Permission.DeleteOrRestore) && !Dirty ?
            Btn("RosterDeleteRestore", action + "…", () => { deleting = true; Changed(); }) : null).WithKey(draft.Id.ToString());
        var needsReason = Dirty && draft.Revision > 0;
        return Split(main, Title(draft), body, Escape, deleting ? action : "保存", needsReason ? reason : null,
            needsReason ? text => { reason = text; Changed(); } : null,
            deleting ? Badge(action, true) : parent is { } id ? Btn("BackToHousehold", $"‹　{names[id]}", Escape).SubtleButton() : null);
    }

    private void FilterBy(Filter next) => Run(ct => ReadListAsync(next, ct));

    private Element NoRecords()
    {
        if (filter.Text.Length > 0 || filter.District.HasValue || filter.Category.HasValue)
            return Empty("条件に合う記録がありません。", Btn("ClearRosterFilters", "条件をクリア", () => FilterBy(new(filter.People, Trash: filter.Trash))));
        return Empty(filter.Trash ? "ごみ箱は空です。" : filter.People ? "人物の登録はまだありません。" :
            Allowed(Permission.EditLedger) ? "最初の世帯を保存すると、家族を追加できます。" : "世帯の登録はまだありません。");
    }

    private Element Lookup(string id, string label, LookupKind kind, Guid? selected, Action<Guid?> change, bool all = false, bool enabled = true)
    {
        LookupOption?[] options = [null, .. lookups.Where(x => x.Kind == kind && (all || x.IsActive || x.Id == selected))];
        return Choice(id, label, options, options.FirstOrDefault(x => x?.Id == selected),
            x => x == null ? all ? "すべて" : "未指定" : x.LabelRaw + (x.IsActive ? "" : "（無効）"),
            x => change(x?.Id), enabled);
    }

    private string LookupName(Guid? id) => lookups.FirstOrDefault(x => x.Id == id)?.LabelRaw ?? "未指定";

    private Element Families()
    {
        if (grouping == 0) return HouseholdTable("HouseholdsGrid", families);
        var groups = families.GroupBy(f => grouping == 1 ? f.Input.DistrictId : f.Input.CategoryId)
            .OrderBy(g => LookupName(g.Key)).ToArray();
        return RecordTable("HouseholdGroups", groups, group => group.Key?.ToString() ?? "none",
            group => FilterBy(grouping == 1 ? filter with { District = group.Key } : filter with { Category = group.Key }),
            group => HouseholdTable("Group" + group.Key, group.ToArray()).Height(Math.Min(320, 56 + group.Count() * 40)),
            (grouping == 1 ? "地区" : "区分", 200, group => LookupName(group.Key)), ("世帯数", 120, group => group.Count()));
    }

    private Element HouseholdTable(string id, IReadOnlyList<HouseholdDetails> rows) =>
        RecordTable(id, rows, h => h.Id.ToString("N"), h =>
        {
            if (h.Id != current?.Id) Navigate(ct => OpenFamilyAsync(h, ct));
        }, filter.Trash ? null : h => Component<RelatedRows, RelatedProps>(new(this, h.Id, generation)).WithKey(h.Id.ToString()),
        ("世帯名", 156, h => h.Input.DisplayNameRaw), ("読み", 148, h => h.Input.ReadingRaw),
        ("地区", 112, h => LookupName(h.Input.DistrictId)), ("区分", 108, h => LookupName(h.Input.CategoryId)),
        ("代表者", 148, h => h.RepresentativeName ?? "未指定"), ("電話番号", 144, h => h.Input.PhoneRaw), ("住所", 256, h => h.Input.AddressRaw));

    private Element People() => Table("PeopleGrid", people, p => p.Id.ToString("N"), p =>
    {
        if (p.Id == current?.Id) return;
        if (p.IsDeleted) Close(() => Select(new Member(p)));
        else Navigate(ct => OpenPersonAsync(p.Id, null, ct));
    }, ("氏名", 156, p => p.Input.NameRaw), ("読み", 156, p => p.Input.ReadingRaw),
       ("別名", 136, p => string.Join("・", p.Aliases.Select(a => a.TextRaw))),
       ("生年月日", 152, p => p.Input.BirthDate?.RawText), ("電話番号", 148, p => p.Input.PhoneRaw), ("住所", 256, p => p.Input.AddressRaw));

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
            var relation = p.Households.First(h => h.HouseholdId == id).RelationshipRaw;
            var text = $"家族　{p.Input.NameRaw} {relation}";
            links.Add(Btn(prefix + "Member" + p.Id, text, () => Navigate(ct => OpenPersonAsync(p.Id, id, ct))).WithKey(p.Id.ToString()));
        }
        foreach (var d in related.Deceased)
            links.Add(Btn(prefix + "Deceased" + d.Id, $"過去帳　{d.Input.SecularNameRaw}", () => Close(() => Runtime.Open(Area.Memorial, d.Id))).WithKey(d.Id.ToString()));
        foreach (var b in related.Spaces)
            links.Add(Btn(prefix + "Space" + b.Id, $"墓所　{b.Input.CodeRaw}", () => Close(() => Runtime.Open(Area.Burial, b.Id))).WithKey(b.Id.ToString()));
        return links.Count == 0 ? Label("関連する記録はありません。", 12) : Toolbar(links.ToArray());
    }
}
