using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using static Danka.NET.UI.WinUI.BurialForm;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private static BurialSpaceKind DefaultSpaceKind(BurialSiteKind kind) => kind switch
    {
        BurialSiteKind.Columbarium => BurialSpaceKind.ColumbariumSlot,
        BurialSiteKind.MemorialHall => BurialSpaceKind.MemorialTabletSlot,
        _ => BurialSpaceKind.GravePlot
    };

    private void AddMapSite() => Master(new Site(Guid.NewGuid(), 0, new("", BurialSiteKind.Cemetery), true));

    private async Task<Guid[]> RegisterMapSlotsAsync(BurialSeries series, Guid? scope, CancellationToken ct)
    {
        var site = catalog.Site ?? throw Missing();
        var node = scope ?? catalog.Scope ?? site.RootNodeId;
        var operation = Operation((site.Id, node, series));
        var command = new RegisterBurialSpaces(operation, operation, site.Id,
            node, DefaultSpaceKind(site.Input.Kind), series);
        var result = await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(command, token), ct);
        var next = await ReadRowsAsync(catalog with { Search = "", Filter = Filter.Active }, ct);
        EnsureActive(ct);
        if (site.Id != SiteId || !InMap) throw MapChanged();
        var ids = series.Resolve(next.Spaces, site.Id, node);
        if (ids[0] != result.Id) throw SaveUncertain();
        catalog = next;
        return ids;
    }

    private void OpenMapSpace(Guid id) => Navigate(async ct =>
    {
        var row = await GetSpaceAsync(id, ct);
        if (row.Input.BurialSiteId != SiteId) throw MapChanged();
        await OpenSpaceAsync(row, ct);
        UnmountMap();
        surface = Surface.Table;
        if (row.Input.Kind == BurialSpaceKind.MemorialTabletSlot && row.Input.UsageStatus != UsageStatus.UnderMaintenance && CanEdit)
            EditTablet(row);
    });

    private Element TabletActions(BurialSpaceDetails row)
    {
        var tablet = row.Tablet;
        return VStack(8,
            Label("位牌", 16, true),
            tablet is null ? Label("位牌は登録されていません。") : VStack(4,
                tablet.Input.InscriptionRaw is { } value ? Label(value) : null,
                tablet.Input.HouseholdId is { } household ? Link("Household", tablet.Id, "世帯", household, Area.Roster) : null,
                tablet.Input.DeceasedRecordId is { } person ? Link("Deceased", tablet.Id, "故人", person, Area.Memorial) : null,
                tablet.Input.NoteRaw is { } note ? Label(note) : null),
            CanEdit ? Btn("EditTablet", tablet is null ? "故人・世帯の位牌を割り当てる…" : "位牌を編集・移動…",
                () => Close(() => EditTablet(row)), !Dirty && row.Input.UsageStatus != UsageStatus.UnderMaintenance) : null,
            CanCorrect && tablet is not null ? Btn("RemoveTablet", "位牌を外す…", () => RemoveMapTablet(row.Id), !Dirty) : null);
    }

    private void EditTablet(BurialSpaceDetails row) => BeginForm(row.Tablet is { } current
        ? new Tablet(current.Id, current.Revision, current.Input)
        : new Tablet(Guid.NewGuid(), 0, new(row.Id)));

    private Element TabletForm(Tablet form)
    {
        var input = form.Input;
        void Change(Func<MemorialTabletInput, MemorialTabletInput> update) =>
            Edit(form, item => item with { Input = update(item.Input) });
        var slots = Spaces.Where(s => s.Input.Kind == BurialSpaceKind.MemorialTabletSlot &&
            (s.Id == space?.Id || s.Input.UsageStatus is UsageStatus.Vacant or UsageStatus.Unknown)).ToDictionary(s => s.Id);
        return VStack(12,
            form.Revision > 0 && slots.ContainsKey(input.BurialSpaceId) ? Choice("TabletPosition", "位牌位置", slots.Keys.ToArray(),
                input.BurialSpaceId, id => $"{catalog.Tree.Path(slots[id].Input.NumberingScopeNodeId)} › {slots[id].Input.CodeRaw}",
                id => Change(i => i with { BurialSpaceId = id }), !pending) : null,
            Label("故人・世帯・表書きのいずれかを指定してください。", 12),
            Reference("TabletDeceased", "故人", LookupKindTarget.Deceased, input.DeceasedRecordId,
                id => Change(i => i with { DeceasedRecordId = id })),
            Reference("TabletHousehold", "世帯", LookupKindTarget.Household, input.HouseholdId,
                id => Change(i => i with { HouseholdId = id })),
            Field("TabletInscription", "表書き", input.InscriptionRaw,
                text => Change(i => i with { InscriptionRaw = OptionalText(text) }), !pending),
            Field("TabletNote", "備考（寺務用）", input.NoteRaw,
                text => Change(i => i with { NoteRaw = OptionalText(text) }), !pending));
    }

    private void RemoveMapTablet(Guid id) => Run(async ct =>
    {
        var selected = await GetSpaceAsync(id, ct);
        if (selected.Tablet is not { } tablet) throw new UseCaseException("TABLET_EMPTY", "この位置には位牌がありません。");
        if (!await Runtime.Interaction.ConfirmAsync("位牌を外す", $"「{selected.Input.CodeRaw}」から位牌を外し、空きにします。", ct)) return;
        EnsureActive(ct);
        if (selected.Input.BurialSiteId != SiteId) throw MapChanged();
        var command = new RemoveMemorialTablet(Operation(tablet), tablet.Id, tablet.Revision);
        await Send(Permission.DeleteOrRestore, (bus, token) => bus.SendAsync(command, token), ct);
        await RefreshSlotsAsync(id, ct);
    });

    private void SwapMapTablets(Guid spaceId, Guid otherSpaceId) => Run(async ct =>
    {
        var first = await GetSpaceAsync(spaceId, ct);
        var second = await GetSpaceAsync(otherSpaceId, ct);
        if (first.Input.BurialSiteId != SiteId || second.Input.BurialSiteId != SiteId) throw MapChanged();
        var command = new SwapMemorialTablets(Operation((first.Id, first.Revision, second.Id, second.Revision)),
            first.Id, first.Revision, second.Id, second.Revision);
        await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(command, token), ct);
        await RefreshSlotsAsync(spaceId, ct);
    });

    private void SetMapUsage(Guid id, UsageStatus status) => Run(async ct =>
    {
        var row = await GetSpaceAsync(id, ct);
        if (row.Input.BurialSiteId != SiteId) throw MapChanged();
        var command = new SaveBurialSpace(Operation((id, row.Revision, status)), id, row.Revision, row.Input with { UsageStatus = status });
        await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(command, token), ct);
        await RefreshSlotsAsync(id, ct);
    });

    private async Task RefreshSlotsAsync(Guid id, CancellationToken ct)
    {
        var next = await ReadRowsAsync(catalog, ct);
        EnsureActive(ct);
        if (SiteId != next.Site?.Id) throw MapChanged();
        if (!InMap) await OpenSpaceAsync(await GetSpaceAsync(id, ct), ct, next);
        else
        {
            catalog = next;
            RefreshMapLabels();
        }
    }
}
