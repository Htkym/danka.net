using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using static Danka.NET.UI.WinUI.BurialForm;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    private Guid? historySelection;
    private IReadOnlyList<IntermentHistoryItem> intermentHistory = [];

    private void StartTransfer(IntermentDetails item, EntryKind kind) => Close(() => BeginForm(
        new Transfer(Guid.NewGuid(), item.Id, item.Revision, item.Input.DeceasedRecordId, kind, new())));

    private bool ReturnBlocked(Relinquish release) => space is null ||
        space.Interments.Any(i => i.Status == CurrentRecordStatus.Current) ||
        space.Rights.Any(r => r.Id != release.PriorId && r.Status == CurrentRecordStatus.Current);

    private Element ReturnForm(Relinquish release) =>
        VStack(12,
            Label("現在の名義　" + Holder(space!.Rights.Single(r => r.Id == release.PriorId).Input)),
            HistoricalDateInput("RelinquishedOn", "返還日（必須）", release.Date,
                change => Edit(release, row => row with { Date = change(row.Date) }), !pending),
            Choice("AfterReturn", "返還後の状態", new[] { UsageStatus.UnderMaintenance, UsageStatus.Vacant }, release.After,
                value => DisplayText.Of(value), value => Edit(release, row => row with { After = value }), !pending),
            ReturnBlocked(release) ? Badge("ほかの使用権や現在の納骨記録が残っているため、返還できません。", true) : null);

    private Element TransferForm(Transfer move) =>
        VStack(12, Label("故人　" + Name(move.DeceasedId)), Label("移動元　" + space!.Input.CodeRaw),
            DestinationPicker("TransferSpace", move.Target, !pending, id =>
            {
                if (id is null) Edit(move, row => row with { Target = null });
                else Run(async ct =>
                {
                    if (id == space.Id) throw new UseCaseException("SAME_SPACE", "元の区画と異なる納骨先を指定してください。");
                    var target = await Send(Permission.Read, (bus, token) => ReadDestinationAsync(bus, id.Value, token), ct);
                    if (draft == move) Edit(move, row => row with { Target = target });
                });
            }),
            HistoricalDateInput("TransferDate", move.Kind == EntryKind.Split ? "分骨日（必須）" : "改葬日（必須）",
                move.Date, change => Edit(move, row => row with { Date = change(row.Date) }), !pending),
            Field("TransferNote", "備考", move.Note, value => Edit(move, row => row with { Note = value }), !pending));

    private void ToggleHistory(IntermentDetails item) => Run(async ct =>
    {
        var selected = space?.Id;
        if (historySelection == item.Id)
        {
            historySelection = null;
            intermentHistory = [];
            return;
        }
        var rows = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetIntermentHistory(item.Input.DeceasedRecordId), token), ct);
        if (space?.Id != selected || draft is not Space) return;
        historySelection = item.Id;
        intermentHistory = rows;
    });

    private Element HistoryRows()
    {
        var byId = intermentHistory.ToDictionary(item => item.Id);
        return VStack(8, intermentHistory.Select(item =>
        {
            var title = item.Site + " › " + item.SpaceCode;
            var previous = item.PredecessorId ?? item.CorrectsRecordId;
            return VStack(2,
                item.SpaceDeleted || item.SpaceId == space!.Id ? Label(title + (item.SpaceDeleted ? "（削除済み）" : "（選択中）"), 14, true)
                    : Btn("HistorySpace-" + item.Id, title, () => Navigate(async ct =>
                    {
                        var target = await GetSpaceAsync(item.SpaceId, ct);
                        var latest = await ReadCatalogAsync(target.Input.BurialSiteId, "", Filter.Active, null, ct);
                        await OpenSpaceAsync(target, ct, latest);
                    })).SubtleButton(),
                Label($"{DisplayText.Of(item.EntryKind)}・{DisplayText.Of(item.IntermentKind)}・{DisplayText.Of(item.Status)}", 12),
                previous is { } id && byId.TryGetValue(id, out var origin) ? Label("元の記録　" + origin.Site + " › " + origin.SpaceCode, 12) : null,
                item.Date is { } date ? Label("納骨日　" + DateText(date), 12) : null,
                item.EndedOn is { } end ? Label("改葬日　" + DateText(end), 12) : null).WithKey(item.Id.ToString());
        }).ToArray());
    }
}

internal static partial class DankaUI
{
    public static async ValueTask<BurialTarget> ReadDestinationAsync(IZendiator bus, Guid id, CancellationToken token)
    {
        var space = await bus.SendAsync(new GetBurialSpace(id), token)
            ?? throw new UseCaseException("BURIAL_NOT_FOUND", "納骨先の区画が見つかりません。");
        if (space.Input.Kind == BurialSpaceKind.MemorialTabletSlot)
            throw new UseCaseException("REFERENCE_INVALID", "位牌位置は納骨先に指定できません。");
        var site = (await bus.SendAsync(new GetBurialSites(), token)).Single(s => s.Id == space.Input.BurialSiteId);
        var tree = new BurialTree(await bus.SendAsync(new GetLocations(site.Id), token));
        var path = tree.Path(space.Input.NumberingScopeNodeId);
        return new(id, space.Revision, $"{site.Input.NameRaw} › {path} › {space.Input.CodeRaw}", space.Input.UsageStatus, space.Input.RestrictionStatus);
    }

    public static Element DestinationPicker(string id, BurialTarget? target, bool enabled, Action<Guid?> select) =>
        target is null ? enabled ? EntityLookupPicker(id, "納骨先の区画", LookupKindTarget.Interment, hit => select(hit.Id)) : Label("納骨先　未指定")
            : VStack(4, SelectedValue(id, "納骨先", target.Name), Toolbar(
                Badge(DisplayText.Of(target.Usage), target.Usage == UsageStatus.UnderMaintenance),
                Badge(DisplayText.Of(target.Restriction), target.Restriction == RestrictionStatus.Restricted),
                Btn(id + "Clear", "選び直す", () => select(null), enabled)),
                target.Usage == UsageStatus.Vacant ? Label(UsageChange(target), 12) : null);

    public static string UsageChange(BurialTarget target) =>
        target.Usage == UsageStatus.Vacant ? "納骨先を「空き」から「使用中」に変更します。" : "";
}
