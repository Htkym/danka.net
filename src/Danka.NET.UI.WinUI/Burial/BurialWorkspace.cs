using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Maps;
using Danka.NET.Domain.Dates;
using static Microsoft.UI.Reactor.GridSize;
using static Danka.NET.UI.WinUI.BurialForm;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace : WorkspaceComponent
{
    private enum Surface { Table, Map, Compare }
    private enum Filter { Active, Review, Trash }

    private sealed record Catalog(IReadOnlyList<BurialSiteDetails> Sites, BurialSiteDetails? Site, BurialTree Tree,
        IReadOnlyList<BurialSpaceListRow> Spaces, Dictionary<Guid, string> Names, string Search, Filter Filter, Guid? Scope);

    private Catalog catalog = new([], null, new([]), [], [], "", Filter.Active, null);
    private Surface surface;
    private bool ready;
    private bool? showTree, stacked;
    private bool Stacked => stacked ?? CompactComparison;
    private bool TreeVisible => showTree ?? (!InMap && draft is null);
    private Guid? SiteId => catalog.Site?.Id;
    private Guid? SelectedSpaceId { get; set; }
    private IReadOnlyList<BurialSpaceListRow> Spaces => catalog.Spaces;
    private BurialSpaceDetails? space;
    private PublishedMapTargets? targets;
    private BurialForm? draft;
    private BurialForm? baseline;
    private bool pending;
    private string? addHolder;
    private string? addContact;
    private bool CanEdit => Allowed(Permission.EditLedger);
    private bool CanCorrect => Allowed(Permission.DeleteOrRestore);
    private bool InMap => surface != Surface.Table;
    protected override bool Dirty => InMap ? MapDirty :
        draft is not null && (pending || draft != baseline || draft.Correction || draft.Consequential);
    protected override bool CanSave => InMap ? CanSaveMap :
        draft is not null && Allowed(draft.Access) && draft.CanSubmit(baseline) &&
        (draft is not Relinquish release || !ReturnBlocked(release));

    protected override async Task LoadAsync(CancellationToken ct)
    {
        var (target, initial) = Runtime.TakeBurialTarget();
        var selected = target is { } id ? await GetSpaceAsync(id, ct) : null;
        catalog = initial is null ? await ReadCatalogAsync(selected?.Input.BurialSiteId, "", Filter.Active, null, ct)
            : CreateCatalog(initial, null, "", Filter.Active, null);
        ready = true;
        if (selected is not null) await OpenSpaceAsync(selected, ct);
    }

    private async Task<Catalog> ReadCatalogAsync(Guid? siteId, string search, Filter filter, Guid? scope, CancellationToken ct)
    {
        var query = new GetBurialCatalog(siteId, search, filter == Filter.Trash);
        var rows = await Send(query.Deleted ? Permission.DeleteOrRestore : Permission.Read, (bus, token) => bus.SendAsync(query, token), ct);
        return CreateCatalog(rows, siteId, search, filter, scope);
    }

    private static Catalog CreateCatalog(BurialCatalog rows, Guid? siteId, string search, Filter filter, Guid? scope)
    {
        var site = siteId.HasValue ? rows.Sites.SingleOrDefault(s => s.Id == siteId) ?? throw Missing() : rows.Sites.FirstOrDefault();
        return new(rows.Sites, site, new(rows.Locations), rows.Spaces, [], search, filter, scope);
    }

    private async Task<Catalog> ReadRowsAsync(Catalog next, CancellationToken ct)
    {
        var deleted = next.Filter == Filter.Trash;
        var query = new GetBurialSpaceList(next.Site?.Id, Search: next.Search, Deleted: deleted);
        var spaces = await Send(deleted ? Permission.DeleteOrRestore : Permission.Read, (bus, token) => bus.SendAsync(query, token), ct);
        return next with { Spaces = spaces };
    }

    private async Task ResolveRightAsync(BurialRightInput input, Dictionary<Guid, string> names, CancellationToken ct)
    {
        if (input.HouseholdId is { } household && !names.ContainsKey(household))
            names[household] = (await Send(Permission.Read, (bus, t) => bus.SendAsync(new GetHousehold(household), t), ct))
                ?.Input.DisplayNameRaw ?? "削除済み世帯";
        foreach (var id in new[] { input.HolderPersonId, input.ContactPersonId }.OfType<Guid>())
            if (!names.ContainsKey(id))
                names[id] = await Send(Permission.Read, (bus, t) => bus.SendAsync(new GetPerson(id), t), ct) is { } person
                    ? NamePairText.Format(person) : "削除済み人物";
    }

    private async Task<BurialSpaceDetails> GetSpaceAsync(Guid id, CancellationToken ct, bool deleted = false) =>
        await Send(deleted ? Permission.DeleteOrRestore : Permission.Read, (bus, token) => bus.SendAsync(new GetBurialSpace(id, deleted), token), ct) ?? throw Missing();

    private static UseCaseException Missing() => new("BURIAL_NOT_FOUND", "対象の施設・区画が見つかりません。");

    private async Task OpenSpaceAsync(BurialSpaceDetails row, CancellationToken ct, Catalog? latest = null)
    {
        var current = latest ?? catalog;
        var names = new Dictionary<Guid, string>(current.Names);
        foreach (var right in row.Rights) await ResolveRightAsync(right.Input, names, ct);
        if (row.Tablet?.Input.HouseholdId is { } household)
            await ResolveRightAsync(new(row.Id, household), names, ct);
        var people = row.Interments.Select(i => i.Input.DeceasedRecordId);
        if (row.Tablet?.Input.DeceasedRecordId is { } person) people = people.Append(person);
        foreach (var id in people.Distinct())
            names[id] = await Send(Permission.Read, (bus, t) => bus.SendAsync(new GetDeceased(id), t), ct) is { } deceased
                ? NamePairText.Format(deceased.Input) : "削除済み故人";
        var published = row.IsDeleted ? null :
            await Send(Permission.Read, (bus, t) => bus.SendAsync(new GetPublishedMapTargets(row.Id), t), ct);
        EnsureActive(ct);
        catalog = current with { Names = names };
        SelectedSpaceId = row.Id;
        space = row;
        targets = published;
        BeginForm(new Space(row.Id, row.Revision, row.Input));
    }

    private void SelectSpace(BurialSpaceListRow row)
    {
        if (InMap)
        {
            Run(async ct =>
            {
                var previous = SelectedSpaceId;
                SelectedSpaceId = row.Id;
                try { await LoadMapsAsync(ct); }
                catch { SelectedSpaceId = previous; throw; }
            });
        }
        else Navigate(async ct => await OpenSpaceAsync(await GetSpaceAsync(row.Id, ct, row.IsDeleted), ct));
    }

    private void ChangeSite(BurialSiteDetails site) => Navigate(async ct =>
    {
        var next = await ReadCatalogAsync(site.Id, catalog.Search, catalog.Filter, null, ct);
        catalog = next;
        SelectedSpaceId = null;
        CloseForm();
        if (InMap) await LoadMapsAsync(ct);
    });

    private void ApplyFilter(string search, Filter filter)
    {
        if (!ready || catalog.Site is null || (search == catalog.Search && filter == catalog.Filter)) return;
        if (filter == Filter.Trash && (!CanCorrect || InMap)) return;
        if ((catalog.Filter == Filter.Trash) != (filter == Filter.Trash))
            Navigate(async ct =>
            {
                catalog = await ReadRowsAsync(catalog with { Search = search, Filter = filter }, ct);
                SelectedSpaceId = null;
                CloseForm();
            });
        else Run(async ct =>
        {
            catalog = search == catalog.Search ? catalog with { Filter = filter }
                : await ReadRowsAsync(catalog with { Search = search, Filter = filter }, ct);
        });
    }

    private void SwitchSurface(int index)
    {
        var next = (Surface)index;
        if (next == surface) return;
        if (next == Surface.Compare && CompactComparison) showTree = null;
        if (InMap && next != Surface.Table)
        {
            surface = next;
            Changed();
            return;
        }
        Navigate(async ct =>
        {
            if (next == Surface.Table)
            {
                if (SelectedSpaceId is { } id) await OpenSpaceAsync(await GetSpaceAsync(id, ct), ct);
                UnmountMap();
            }
            else
            {
                if (catalog.Filter == Filter.Trash)
                {
                    catalog = await ReadRowsAsync(catalog with { Filter = Filter.Active }, ct);
                    SelectedSpaceId = null;
                }
                await LoadMapsAsync(ct);
                CloseForm();
            }
            surface = next;
        });
    }

    private void OpenPublished(PublishedMapTarget target) => Navigate(async ct =>
    {
        await OpenTargetAsync(target, ct);
        CloseForm();
        surface = Surface.Map;
    });

    private void BeginForm(BurialForm? form)
    {
        draft = baseline = form;
        historySelection = null;
        intermentHistory = [];
        ResetAutoSave();
        pending = false;
        addHolder = addContact = null;
        CancelNewPerson();
    }

    private void CloseForm()
    {
        space = null;
        targets = null;
        BeginForm(null);
    }

    private void Edit<T>(T shown, Func<T, T> change) where T : BurialForm
    {
        if (pending || draft is not T latest || latest.Id != shown.Id || latest.Revision < shown.Revision || !Allowed(latest.Access)) return;
        draft = change(latest);
        NotifyDraftChanged();
        DetailChanged();
    }

    protected override void Escape()
    {
        if (InMap) EscapeMap();
        else if (draft is not null) Close(CloseForm);
    }

    protected override void OnUnmount() => UnmountMap();

    protected override void Discard()
    {
        if (InMap) DiscardMap();
        else if (space is { } current) BeginForm(new Space(current.Id, current.Revision, current.Input));
        else CloseForm();
    }

    protected override Element View()
    {
        if (!ready) return Error.Length == 0 ? Label("読み込み中") :
            Empty("墓所を読み込めませんでした。", Btn("RetryBurial", "再試行", () => Run(LoadAsync)));
        var empty = catalog.Site is null;
        var toolbar = Toolbar(
            empty ? null : Switcher("BurialSurface", ["台帳一覧", "図面", "台帳と図面を並べる"], (int)surface, SwitchSurface),
            !empty && surface == Surface.Compare ? Btn("ComparisonLayout", Stacked ? "左右に分割" : "上下に分割", () =>
            {
                stacked = !Stacked;
                Changed();
            }) : null,
            empty ? null : Choice("BurialSite", "施設", catalog.Sites, catalog.Site!, s => s.Input.NameRaw, ChangeSite)
                .Header("").Width(148).ToolTip("施設"),
            !empty && CanEdit ? Btn("BurialMapNewSite", "＋ 墓地・施設を追加", AddMapSite) : null,
            empty ? null : Btn("BurialTreeToggle", TreeVisible ? "階層を隠す" : "階層を表示", () => { showTree = !TreeVisible; Changed(); })
                .ToolTip(catalog.Scope is { } node ? catalog.Tree.Path(node) : "全体"),
            empty ? null : Search("BurialSearch", catalog.Search, s => ApplyFilter(s, catalog.Filter), "区画・氏名・世帯・戒名・法名"),
            empty ? null : Switcher("BurialFilter", CanCorrect && !InMap ? ["すべて", "未確認", "ごみ箱"] : ["すべて", "未確認"],
                (int)catalog.Filter, i => ApplyFilter(catalog.Search, (Filter)i)),
            !InMap && !empty && CanEdit && catalog.Filter != Filter.Trash ? Btn("BurialNewSeries", "連番区画を追加", NewSeries) : null,
            !InMap && !empty && CanEdit && catalog.Filter != Filter.Trash ? Btn("BurialNewSpace", "区画を追加", NewSpace, true, true) : null);
        var table = empty ? Empty("施設がありません。", CanEdit ? SiteButton() : null) : SpaceTable();
        if (InMap && !empty) return WithToolbar(toolbar, MapWin2DWorkspace(surface == Surface.Compare ? table : null))
            .WithKey(surface.ToString());
        return WithToolbar(toolbar, Split(WithTree(table), draft is null ? null : Editor));
    }

    private Element Editor() => Detail(FormTitle(draft!), Editor(draft!), Escape, pending ? "保存結果を再確認" : draft!.Action,
        header: FormHeader());

    private Element WithTree(Element main)
    {
        return Grid([Px(TreeVisible && SiteId.HasValue ? 184 : 0), Star()], [Star()],
            TreeVisible && SiteId.HasValue ? LocationFilter().Margin(right: 8) : null, main.Grid(column: 1));
    }
}
