using Danka.NET.Application.Burial;
using Danka.NET.Domain.Dates;
using static Danka.NET.UI.WinUI.BurialForm;
using static Microsoft.UI.Reactor.GridSize;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private Catalog? displayed;
    private Guid? displayedId;
    private BurialSpaceListRow[] visible = [];

    private Element LocationFilter()
    {
        var site = catalog.Site!;
        var tree = catalog.Tree;
        var selected = tree.Find(catalog.Scope) ?? tree.Find(site.RootNodeId)!;
        var filter = TreeView(tree.Roots, node => node.Id.ToString(), tree.Children,
            node => Label(node.NameRaw, 14, node.Id == selected.Id)
                .ToolTip(tree.Path(node.Id)).OnMount(element => element.Loaded += (_, _) =>
                {
                    for (var item = element; item is not null; item = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(item) as Microsoft.UI.Xaml.FrameworkElement)
                    {
                        if (item is not Microsoft.UI.Xaml.Controls.TreeViewItem) continue;
                        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(item, "BurialNode-" + node.Id);
                        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, node.NameRaw);
                        break;
                    }
                })) with
        {
            IsExpanded = node => node.Kind == LocationKind.Root || tree.Contains(node.Id, selected.Id),
            OnItemInvoked = node =>
            {
                catalog = catalog with { Scope = node.Kind == LocationKind.Root ? null : node.Id };
                Changed();
            }
        };
        return Grid([Star()], [Auto, Star(), Auto],
            Label("施設内の階層", 16, true).Margin(8, 4),
            filter.AutomationId("BurialHierarchy").AutomationName("階層で絞り込む").Margin(0, 8).Grid(row: 1),
            !InMap && CanEdit ? VStack(8,
                Btn("BurialNewLocation", "階層を追加", () => Master(new Node(Guid.NewGuid(), 0,
                    new(site.Id, selected.Id, LocationKind.Area, ""), "0"))),
                selected.ParentId is { } parent ? Btn("BurialEditLocation", "階層を編集", () =>
                    Master(new Node(selected.Id, selected.Revision, new(site.Id, parent, selected.Kind, selected.NameRaw,
                        selected.CodeRaw, selected.SortOrder), selected.SortOrder.ToString()))) : null,
                Btn("BurialEditSite", "施設を編集", () => Master(new Site(site.Id, site.Revision, site.Input))),
                SiteButton()).Grid(row: 2) : null);
    }

    private Element SiteButton() => Btn("BurialNewSite", "施設を追加", () =>
        Master(new Site(Guid.NewGuid(), 0, new("", BurialSiteKind.Cemetery), catalog.Site is null)), true, catalog.Site is null);

    private void Master(BurialForm form) => Close(() =>
    {
        if (InMap) UnmountMap();
        surface = Surface.Table;
        CloseForm();
        BeginForm(form);
    });

    private void NewSpace()
    {
        if (catalog.Site is not { } site) return;
        var input = new BurialSpaceInput(site.Id, catalog.Scope ?? site.RootNodeId, "",
            DefaultSpaceKind(site.Input.Kind));
        Master(new Space(Guid.NewGuid(), 0, input));
    }

    private Element SpaceTable()
    {
        if (displayed != catalog || displayedId != SelectedSpaceId)
        {
            displayed = catalog;
            displayedId = SelectedSpaceId;
            visible = Spaces.Where(row => catalog.Tree.Contains(catalog.Scope, row.Input.NumberingScopeNodeId)
                && (catalog.Filter != Filter.Review || row.Input.CheckStatus != VerificationStatus.Confirmed)).ToArray();
        }
        var selectedOutside = SelectedSpaceId is not null && !visible.Any(s => s.Id == SelectedSpaceId);
        var rows = visible.Length == 0 ? Empty(catalog.Filter == Filter.Trash ? "ごみ箱は空です。" :
            catalog.Scope is not null || catalog.Search.Length > 0 || catalog.Filter == Filter.Review
                ? "条件に合う区画がありません。" : "区画がありません。") :
            Table("BurialSpacesGrid", visible, row => row.Id.ToString(), SelectSpace,
                ("区画番号", 148, row => row.Input.CodeRaw + (row.Id == SelectedSpaceId ? "　選択中" : "")),
                ("施設・階層", 188, row => $"{catalog.Site!.Input.NameRaw} › {catalog.Tree.Path(row.Input.NumberingScopeNodeId)}"),
                ("種別", 116, row => DisplayText.Of(row.Input.Kind)),
                ("使用状況", 108, row => new StatusCell(DisplayText.Of(row.Input.UsageStatus), row.Input.UsageStatus == UsageStatus.Unknown)),
                ("確認状況", 120, row => new StatusCell(DisplayText.Of(row.Input.CheckStatus), row.Input.CheckStatus != VerificationStatus.Confirmed)),
                ("使用者・位牌", 208, row => row.CurrentHolders),
                ("利用制限", 108, row => DisplayText.Of(row.Input.RestrictionStatus)));
        return !selectedOutside ? rows : Grid([Star()], [Auto, Star()],
            Badge($"絞り込み外の選択　{space?.Input.CodeRaw ?? MapCode(SelectedSpaceId)}", true).Margin(8),
            rows.Grid(row: 1));
    }

    private string Name(Guid id) => catalog.Names.GetValueOrDefault(id) ?? "要確認";

    private string Holder(BurialRightInput input) => string.Join(" ・ ",
        new[] { input.HouseholdId, input.HolderPersonId }.OfType<Guid>().Select(Name));

    private string FormTitle(BurialForm form) => form switch
    {
        Site s => s.Revision == 0 ? "施設を追加" : "施設を編集",
        Node n => n.Revision == 0 ? "階層を追加" : "階層を編集",
        Space s => s.Revision == 0 ? "区画を追加" : space!.Input.CodeRaw,
        _ => form.Action
    };

    private Element? FormHeader()
    {
        if (draft is null or Site) return null;
        if (space is not null && draft is not Space)
            return Btn("BurialReturnSpace", $"{catalog.Site!.Input.NameRaw} › {space.Input.CodeRaw}",
                () => Close(Discard)).SubtleButton();
        return Label(catalog.Site!.Input.NameRaw, 12);
    }

    private Element Editor(BurialForm form)
    {
        var enabled = CanEdit && !pending;
        return form switch
        {
            Site site => VStack(12,
                Field("BurialSiteName", "施設名（必須）", site.Input.NameRaw,
                    s => Edit(site, item => item with { Input = item.Input with { NameRaw = s } }), enabled),
                Choice("BurialSiteKind", "種別", Enum.GetValues<BurialSiteKind>(), site.Input.Kind, v => DisplayText.Of(v),
                    v => Edit(site, item => item with { Input = item.Input with { Kind = v } }), enabled),
                Field("BurialSiteNote", "備考", site.Input.NoteRaw,
                    s => Edit(site, item => item with { Input = item.Input with { NoteRaw = OptionalText(s) } }), enabled)),
            Node node => VStack(12,
                Label("上位階層　" + catalog.Tree.Path(node.Input.ParentId)),
                Field("BurialLocationName", "階層名（必須）", node.Input.NameRaw,
                    s => Edit(node, item => item with { Input = item.Input with { NameRaw = s } }), enabled),
                Choice("BurialLocationKind", "種類", Enum.GetValues<LocationKind>().Where(k => k != LocationKind.Root).ToArray(),
                    node.Input.Kind, k => DisplayText.Of(k), k => Edit(node, item => item with { Input = item.Input with { Kind = k } }),
                    enabled && node.Revision == 0),
                Field("BurialLocationCode", "階層番号", node.Input.CodeRaw,
                    s => Edit(node, item => item with { Input = item.Input with { CodeRaw = OptionalText(s) } }), enabled, japanese: false),
                Field("BurialLocationOrder", "表示順", node.Order, s => Edit(node, item => item with { Order = s }), enabled, japanese: false)),
            Space record => SpaceForm(record, enabled && space?.IsDeleted != true),
            Series series => SeriesForm(series, enabled),
            Tablet tablet => TabletForm(tablet),
            Right right => RightForm(right),
            Relinquish release => ReturnForm(release),
            Transfer move => TransferForm(move),
            Interment interment => IntermentForm(interment),
            _ => VStack(12, Badge(form.Action, true), Label(Confirmation(form)))
        };
    }

    private static string? OptionalText(string text) => text.Length == 0 ? null : text;

    private Element SpaceForm(Space record, bool enabled)
    {
        var input = record.Input;
        void Change(Func<BurialSpaceInput, BurialSpaceInput> update) =>
            Edit(record, item => item with { Input = update(item.Input) });
        return VStack(12,
            space?.IsDeleted == true ? Badge("削除済み", true) : null,
            Choice("BurialScope", "番号を管理する階層", catalog.Tree.Nodes.Select(n => n.Id).ToArray(), input.NumberingScopeNodeId,
                catalog.Tree.Path, id => Change(i => i with { NumberingScopeNodeId = id }), enabled),
            Field("BurialCode", "区画番号（必須）", input.CodeRaw, s => Change(i => i with { CodeRaw = s }), enabled, japanese: false),
            Choice("BurialKind", "区画の種別", Enum.GetValues<BurialSpaceKind>(), input.Kind, v => DisplayText.Of(v),
                v => Change(i => i with { Kind = v }), enabled),
            Choice("BurialUsage", "使用状況", Enum.GetValues<UsageStatus>(), input.UsageStatus, v => DisplayText.Of(v),
                v => Change(i => i with { UsageStatus = v }), enabled),
            Choice("BurialVerification", "所在の確認", Enum.GetValues<VerificationStatus>(), input.CheckStatus, v => DisplayText.Of(v),
                v => Change(i => i with { CheckStatus = v }), enabled),
            Field("BurialEvidence", input.CheckStatus == VerificationStatus.Confirmed ? "確認根拠（必須）" : "確認根拠",
                input.CheckReasonRaw, s => Change(i => i with { CheckReasonRaw = OptionalText(s) }), enabled),
            space?.CheckedAtUtc is { } at ? Label($"最終確認　{at.ToLocalTime():yyyy/MM/dd HH:mm}", 12) : null,
            Choice("BurialRestriction", "利用制限", Enum.GetValues<RestrictionStatus>(), input.RestrictionStatus, v => DisplayText.Of(v),
                v => Change(i => i with { RestrictionStatus = v }), enabled),
            Field("BurialRestrictionNote", "制限の備考", input.RestrictionNoteRaw,
                s => Change(i => i with { RestrictionNoteRaw = OptionalText(s) }), enabled),
            Field("BurialNote", "区画の備考", input.NoteRaw, s => Change(i => i with { NoteRaw = OptionalText(s) }), enabled),
            space is { IsDeleted: false } current ? current.Input.Kind == BurialSpaceKind.MemorialTabletSlot
                ? TabletActions(current) : Relations(current) : null,
            CanCorrect && space is { } row ? Btn("BurialDeletion", row.IsDeleted ? "区画を復元…" : "区画を削除…",
                () => Close(() => BeginForm(new DeleteSpace(row.Id, row.Revision, !row.IsDeleted))), !Dirty) : null);
    }
}
