using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Settings;
using static Danka.NET.UI.WinUI.RosterDraft;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace : WorkspaceComponent
{
    private sealed record Filter(bool People = false, string Text = "", bool Trash = false, Guid? District = null, Guid? Category = null);
    private sealed record Relations(IReadOnlyList<PersonListRow> People, IReadOnlyList<DeceasedListRow> Deceased, IReadOnlyList<BurialSpaceListRow> Spaces);
    private Filter filter = new();
    private IReadOnlyList<HouseholdListRow> families = [];
    private IReadOnlyList<PersonListRow> people = [];
    private IReadOnlyList<LookupOption> lookups = [];
    private readonly Dictionary<Guid, string> names = [];
    private RosterDraft? current, baseline;
    private Guid? parent;
    private bool deleting, loaded;
    private string reason = "";
    private int grouping;
    private Relations? relatives;
    private int generation;
    protected override bool Dirty => importing ? importReason.Length > 0 : deleting || current?.ChangedFrom(baseline) == true;
    protected override bool CanSave => importing
        ? importBatch is { CancelledAt: null } && Allowed(Permission.DeleteOrRestore) && !string.IsNullOrWhiteSpace(importReason)
        : Dirty && (deleting || current is Member { RemovingName: true } ? Allowed(Permission.DeleteOrRestore) : Allowed(Permission.EditLedger)) &&
        (deleting || current is not Member { NameValid: false }) &&
        (current?.Revision == 0 || !string.IsNullOrWhiteSpace(reason));

    protected override async Task LoadAsync(CancellationToken ct)
    {
        var settings = await Send(Permission.Read, (b, t) => b.SendAsync(new GetDirectorySettings(), t), ct);
        lookups = settings.Lookups;
        await ReadListAsync(filter, ct);
        var familyTree = Runtime.HasFamilyTreeTarget;
        if (Runtime.TakeTarget(Area.Roster) is not { } target) return;
        if (familyTree)
        {
            await LoadTreeAsync(new(null, target), target, ct);
            return;
        }
        var household = await Send(Permission.Read, (b, t) => b.SendAsync(new GetHousehold(target), t), ct);
        if (household is not null) await OpenFamilyAsync(household, ct);
        else
        {
            await ReadListAsync(new(People: true), ct);
            await OpenPersonAsync(target, null, ct);
        }
    }

    private async Task ReadListAsync(Filter next, CancellationToken ct)
    {
        var permission = next.Trash ? Permission.DeleteOrRestore : Permission.Read;
        if (next.People)
        {
            people = await Send(permission, (b, t) => b.SendAsync(new GetPersonList(next.Text, Deleted: next.Trash), t), ct);
        }
        else
        {
            var entries = await Send(permission, (b, t) =>
                b.SendAsync(new GetHouseholdList(next.Text, next.District, next.Category, next.Trash), t), ct);
            foreach (var row in entries) names[row.Id] = row.DisplayNameRaw;
            families = entries;
        }
        filter = next;
        loaded = true;
        generation++;
    }

    private async Task<Relations> RelatedAsync(Guid id, CancellationToken ct)
    {
        var members = await Send(Permission.Read, (b, t) => b.SendAsync(new GetPersonList(HouseholdId: id), t), ct);
        var deceased = await Send(Permission.Read, (b, t) => b.SendAsync(new GetDeceasedList(HouseholdId: id), t), ct);
        var graves = await Send(Permission.Read, (b, t) => b.SendAsync(new GetBurialSpaceList(HouseholdId: id), t), ct);
        return new(members, deceased, graves);
    }

    private void Select(RosterDraft? record, Guid? householdId = null, Relations? related = null)
    {
        current = baseline = record;
        parent = householdId;
        relatives = related;
        deleting = false;
        reason = "";
    }

    private async Task OpenFamilyAsync(HouseholdDetails family, CancellationToken ct)
    {
        var related = family.IsDeleted ? null : await RelatedAsync(family.Id, ct);
        names[family.Id] = family.Input.DisplayNameRaw;
        Select(new Family(family), related: related);
    }

    private async Task FamilyByIdAsync(Guid id, CancellationToken ct, bool deleted = false)
    {
        var family = await Send(deleted ? Permission.DeleteOrRestore : Permission.Read, (b, t) => b.SendAsync(new GetHousehold(id, deleted), t), ct) ?? throw Missing();
        await OpenFamilyAsync(family, ct);
    }

    private async Task OpenPersonAsync(Guid id, Guid? householdId, CancellationToken ct, bool link = false, bool deleted = false)
    {
        var person = await Send(deleted ? Permission.DeleteOrRestore : Permission.Read, (b, t) => b.SendAsync(new GetPerson(id, deleted), t), ct) ?? throw Missing();
        foreach (var household in person.Households)
            if (!names.ContainsKey(household.HouseholdId))
                names[household.HouseholdId] = (await Send(Permission.Read, (b, t) =>
                    b.SendAsync(new GetHousehold(household.HouseholdId), t), ct))?.Input.DisplayNameRaw ?? "登録済みの世帯";
        var member = new Member(person);
        Select(member, householdId);
        if (link && householdId.HasValue) current = member.Link(householdId.Value);
    }

    private static UseCaseException Missing() => new("NOT_FOUND", "関連する記録を開けません。削除や変更がないか確認してください。");

    private void CreatePerson(Guid? householdId = null, string name = "")
    {
        var person = new Member(new PersonDetails(Guid.NewGuid(), 0, new(""), [], [], false));
        if (householdId is { } id) person = person.Link(id);
        Select(person, householdId);
        if (name.Length != 0) current = person with { Value = person.Value with { Input = new(name) } };
    }

    protected override async Task SaveAsync(CancellationToken ct)
    {
        if (importing) { await UndoImportAsync(ct); return; }
        if (current is not { } draft || !CanSave) return;
        var why = draft.Revision == 0 ? null : reason;
        var operation = Operation((draft, why, deleting), static (a, b) =>
            a.deleting == b.deleting && a.why == b.why && !a.draft.ChangedFrom(b.draft));
        var back = parent;
        var deletingRecord = deleting;
        if (deleting && !await Runtime.Interaction.ConfirmAsync(draft.Deleted ? "復元しますか。" : "ごみ箱に移しますか。",
            $"{Title(draft)}　{why}", ct)) return;
        if (!deleting && draft is Member { RemovingName: true } removing &&
            !await Runtime.Interaction.ConfirmAsync("生前戒名・法名の登録を取り消しますか。", $"「{removing.CurrentName!.Input.NameRaw}」は履歴に残ります。", ct)) return;
        EnsureActive(ct);
        if (draft != current || back != parent || deleting != deletingRecord || why != (draft.Revision == 0 ? null : reason) || !CanSave)
            throw Missing();
        switch (draft)
        {
            case Family h when deleting:
                await Send(Permission.DeleteOrRestore, (b, t) => b.SendAsync(new SetHouseholdDeleted(operation, h.Id, h.Revision, !h.Deleted, why!), t), ct);
                break;
            case Member p when deleting:
                await Send(Permission.DeleteOrRestore, (b, t) => b.SendAsync(new SetPersonDeleted(operation, p.Id, p.Revision, !p.Deleted, why!), t), ct);
                break;
            case Family { RegisterTogether: true } h:
                var bundle = new RegisterHouseholdBundle(operation, h.Id, h.Value.Input, h.Initial[0], h.Initial.Skip(1).ToArray());
                await Send(Permission.EditLedger, (b, t) => b.SendAsync(bundle, t), ct);
                break;
            case Family h:
                await Send(Permission.EditLedger, (b, t) => b.SendAsync(new SaveHousehold(operation, h.Id, h.Revision, h.Value.Input, why), t), ct);
                break;
            case Member p:
                var input = p.Value.Input with { BirthDate = p.Birth.ToDate(User.UserId) };
                var command = new SavePerson(operation, p.Id, p.Revision, input, why)
                {
                    Aliases = p.Value.Aliases, Households = p.Value.Households, LivingName = p.NameChange(User.UserId)
                };
                await Send(p.RemovingName ? Permission.DeleteOrRestore : Permission.EditLedger, (b, t) => b.SendAsync(command, t), ct);
                break;
        }
        await ReadListAsync(filter, ct);
        if (deleting) Select(null);
        else if (back.HasValue) await FamilyByIdAsync(back.Value, ct);
        else if (draft is Family) await FamilyByIdAsync(draft.Id, ct);
        else await OpenPersonAsync(draft.Id, null, ct);
        Status = "保存しました。";
    }

    private void Edit<T>(T shown, Func<T, T> change, bool textOnly = false) where T : RosterDraft
    {
        if (Busy || deleting || current is not T latest || latest.Id != shown.Id || latest.Revision != shown.Revision) return;
        var alreadyDirty = textOnly && Dirty;
        current = change(latest);
        if (!Dirty) reason = "";
        else if (alreadyDirty) return;
        DetailChanged();
    }

    protected override void Discard()
    {
        if (importing) { importReason = ""; return; }
        current = baseline;
        deleting = false;
        reason = "";
    }

    protected override void Escape()
    {
        if (tree is not null)
        {
            if (connecting is not null) { connecting = null; DetailChanged(); }
            else if (showSuggestions || showPdf) { showSuggestions = showPdf = false; Changed(); }
            else if (treeSelection.HasValue) ChooseCard(null);
            else Close(ClearTree);
            return;
        }
        if (importing) { Close(CloseImportDetail); return; }
        if (parent is { } id) Navigate(ct => FamilyByIdAsync(id, ct));
        else if (current is not null) Close(() => Select(null));
    }

    protected override void OnUnmount()
    {
        ClearImport();
        ClearTree();
        Select(null);
        families = [];
        people = [];
        names.Clear();
    }
}
