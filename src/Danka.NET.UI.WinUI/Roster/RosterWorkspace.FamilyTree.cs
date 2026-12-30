using Danka.NET.Application.Export;
using Danka.NET.Application.Genealogy;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Genealogy;
using Microsoft.UI.Xaml;
using static Danka.NET.UI.WinUI.RosterDraft;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private enum ConnectAs { Parent, Spouse, Child }
    private FamilyTree? tree;
    private FamilyTreeLayout layout = null!;
    private GetFamilyTree treeQuery = null!;
    private Guid? treeSelection;
    private ConnectAs? connecting;
    private bool jointChild, specialLineage;
    private bool showSuggestions, showPdf;
    private IReadOnlyList<FamilyConnection> suggestions = [];
    private readonly HashSet<FamilyConnection> approved = [];

    private Element RosterTabs() => Switcher("RosterView", ["世帯一覧", "家系図", "全人物"],
        tree is not null ? 1 : filter.People ? 2 : 0, index =>
        {
            if (index == 1)
            {
                OpenTree();
                return;
            }
            Navigate(async ct =>
            {
                await ReadListAsync(filter with { People = index == 2 }, ct);
                ClearTree();
                Select(null);
            });
        });

    private void OpenTree(Guid? householdId = null) => Navigate(async ct =>
    {
        Guid? personId = null;
        if (householdId is null && current is { Revision: > 0, Deleted: false } record)
        {
            householdId = record is Family ? record.Id : parent;
            if (record is Member) personId = record.Id;
        }
        var first = families.FirstOrDefault(f => !f.IsDeleted)?.Id;
        if (filter != new Filter()) await ReadListAsync(new(), ct);
        if (householdId is null && personId is null) householdId = first ?? families.FirstOrDefault()?.Id;
        if (householdId is null && personId is null)
        {
            Status = "先に世帯を追加してください。";
            return;
        }
        await LoadTreeAsync(new(householdId, personId), personId, ct);
    });

    private async Task LoadTreeAsync(GetFamilyTree query, Guid? focus, CancellationToken ct)
    {
        var loadedTree = await Send(Permission.Read, (bus, t) => bus.SendAsync(query, t), ct);
        var drawing = await Task.Run(() => FamilyTreeLayout.Calculate(loadedTree.Members, loadedTree.Connections), ct);
        EnsureActive(ct);
        if (loadedTree.HouseholdId != tree?.HouseholdId) treeZoom = null;
        Select(null);
        ClearTree();
        tree = loadedTree;
        treeQuery = new(loadedTree.HouseholdId, loadedTree.HouseholdId is null ? query.PersonId : null, query.IncludeRelatives);
        layout = drawing;
        suggestions = FamilyTreeGraph.Suggest(tree.Members, tree.Connections);
        if (focus is { } id && layout.Cards.ContainsKey(id)) treeSelection = id;
    }

    private void ClearTree()
    {
        tree = null;
        treeSelection = null;
        connecting = null;
        showSuggestions = showPdf = false;
        suggestions = [];
        approved.Clear();
        treeButtons.Clear();
    }

    private void ChooseCard(Guid? person)
    {
        if (Busy || tree is null || person is { } id && !layout.Cards.ContainsKey(id)) return;
        treeSelection = person;
        connecting = null;
        showSuggestions = showPdf = false;
        Changed();
    }

    private Element TreeView(FamilyTree shown)
    {
        var editable = Allowed(Permission.EditLedger);
        var selected = families.FirstOrDefault(h => h.Id == shown.HouseholdId);
        Element home = selected is null ? Label(shown.Title, 17, true) :
            Choice("TreeHousehold", "世帯", families, selected, h => h.DisplayNameRaw,
                h => { if (h.Id != selected.Id) OpenTree(h.Id); }).Header("").Width(182);
        void Zoom(double? value)
        {
            treeZoom = value;
            Changed();
        }
        var toolbar = VStack(8,
            Toolbar(RosterTabs(), home,
                Check("TreeRelatives", "別世帯の親族も表示", treeQuery.IncludeRelatives,
                    value => Run(ct => LoadTreeAsync(treeQuery with { IncludeRelatives = value }, treeSelection, ct)))),
            Toolbar(
                Btn("TreeZoomIn", "＋ 大きく", () => Zoom(Math.Min(2, TreeScale * 1.25)), TreeScale < 2),
                Btn("TreeActual", "100%", () => Zoom(1)),
                Btn("TreeZoomOut", "－ 小さく", () => Zoom(Math.Max(0.1, TreeScale / 1.25)), TreeScale > 0.1),
                Btn("TreeFit", "全体を表示", () => Zoom(null)),
                Label($"{TreeScale:P0}").VAlign(VerticalAlignment.Center).Foreground(Theme.SecondaryText),
                Allowed(Permission.ExportLedgerPdf) ? Btn("TreePdf", "家系図PDF…", () =>
                {
                    showPdf = true;
                    showSuggestions = false;
                    Changed();
                }, shown.Members.Count > 0, true) : null),
            editable && suggestions.Count > 0 && !showSuggestions ?
                Toolbar(Label("登録済みの続柄から家系図のつながり候補を作れます。").VAlign(VerticalAlignment.Center),
                    Btn("TreeSuggest", $"候補を確認（{suggestions.Count}件）", () =>
                    {
                        showSuggestions = true;
                        showPdf = false;
                        approved.Clear();
                        Changed();
                    })) : null);
        return WithToolbar(toolbar, Split(FamilyTreeCanvas(), showPdf || showSuggestions || treeSelection.HasValue ? TreeInspector : null));
    }

    private Element TreeInspector()
    {
        if (tree is not { } shown) return Border(null);
        if (showSuggestions) return Suggestions(shown);
        if (showPdf) return PrintOptions(shown);
        if (treeSelection is not { } selected || !layout.Cards.TryGetValue(selected, out var card)) return Border(null);
        var member = card.Member;
        var editable = Allowed(Permission.EditLedger);
        var summary = Pair(VStack(4, Label(member.DeathDate is null ? "氏名" : "俗名").Foreground(Theme.SecondaryText),
                Label(member.NameRaw, 18, true), Label(member.ReadingRaw ?? "")),
            VStack(4, Label("戒名・法名").Foreground(Theme.SecondaryText),
                Label(member.DharmaNameRaw ?? "未登録", 18, true), Label(member.DharmaReadingRaw ?? "")));
        var family = shown.Links.Where(l => l.Input.FirstPersonId == selected || l.Input.SecondPersonId == selected).ToArray();
        var partners = family.Where(l => l.Input is { Kind: KinshipKind.Spouse, LineageKind: LineageKind.Standard }).ToArray();
        Guid? spouse = partners.Length == 1 ? Other(partners[0], selected) : null;
        Element Action(string id, string label, ConnectAs mode) =>
            Btn(id, label, () =>
            {
                connecting = mode;
                jointChild = mode == ConnectAs.Child && spouse.HasValue;
                specialLineage = false;
                DetailChanged();
            }).HAlign(HorizontalAlignment.Stretch).MinHeight(44);
        return Detail(FamilyCardText.Caption(member), VStack(12,
            summary, Label(FamilyCardText.Dates(member)).Foreground(Theme.SecondaryText),
            editable && connecting is { } mode ? ConnectPanel(shown, member, mode, spouse) : VStack(10,
                editable ? Action("TreeAddParent", "＋ 親（父・母）をつなぐ", ConnectAs.Parent) : null,
                editable ? Action("TreeAddSpouse", "＋ 配偶者（夫・妻）をつなぐ", ConnectAs.Spouse) : null,
                editable ? Action("TreeAddChild", "＋ 子どもをつなぐ", ConnectAs.Child) : null,
                editable ? SiblingOrder(shown, selected) : null,
                family.Length > 0 ? Label("つながっている人", 16, true) : null,
                VStack(8, family.Select(link => ConnectionRow(shown, selected, link).WithKey(link.Id.ToString())).ToArray()),
                Btn("TreeOpenPerson", "人物詳細を開く", () => Close(() => Runtime.Open(Area.Roster, selected))))).WithKey(selected.ToString()),
            () => ChooseCard(null));
    }

    private static Guid Other(KinshipLinkDetails link, Guid id) =>
        link.Input.FirstPersonId == id ? link.Input.SecondPersonId : link.Input.FirstPersonId;

    private Element PrintOptions(FamilyTree shown)
    {
        Element Output(string id, string title, bool office) => Btn(id, title, () => Run(ct =>
            ExportReportAsync(new ReportSelection.FamilyTree(treeQuery, shown.ContentChangeSequence, office),
                office ? "家系図（寺務控え）" : "家系図（檀家お渡し用）",
                $"{shown.Title}の家系図（{shown.Members.Count}人）を保存します。" +
                    (treeQuery.IncludeRelatives ? "別世帯の親族も含みます。" : "") +
                    (office ? "世帯番号と続柄の備考を含みます。寺務用に保管してください。" : "世帯番号や内部備考は含みません。"),
                () => ReferenceEquals(shown, tree), ct)), primary: !office).HAlign(HorizontalAlignment.Stretch).MinHeight(44);
        return Detail("家系図をPDFに保存", VStack(16,
            Label($"{shown.Title}　{shown.Members.Count}人　A4横", 16, true),
            Output("TreeHandout", "檀家お渡し用（内部備考を含めない）", false),
            Output("TreeOffice", "寺務控え（世帯番号・備考を含む）", true)),
            () => { showPdf = false; Changed(); });
    }
}
