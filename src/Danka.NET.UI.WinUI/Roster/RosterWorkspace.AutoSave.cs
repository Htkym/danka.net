using Danka.NET.Application.Ledger;
using static Danka.NET.UI.WinUI.RosterDraft;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private bool refreshList;

    protected override object? AutoSaveTarget =>
        current is { Revision: > 0, Deleted: false } draft && !deleting && Allowed(Permission.EditLedger)
        && (AutoSaving || draft is not Member member || baseline is not Member initial || !member.RequiresConfirmation(initial))
            ? draft.Selection : null;

    protected override Func<Guid, CancellationToken, Task<Action>>? CaptureAutoSave()
    {
        if (current is Family home)
        {
            var input = home.ForSave();
            HouseholdService.ValidateInput(input);
            var representative = relatives?.People.FirstOrDefault(p => p.Id == input.RepresentativePersonId);
            return async (operation, ct) =>
            {
                var result = await Send(Permission.EditLedger, (b, t) =>
                    b.SendAsync(new SaveHousehold(operation, home.Id, home.Revision, input), t), ct);
                return () =>
                {
                    Rebase(home, result.Revision);
                    names[home.Id] = input.DisplayNameRaw;
                    var row = new HouseholdListRow(home.Id, false, input.DisplayNameRaw, representative?.ReadingRaw,
                        input.PhoneRaw, input.AddressRaw, input.DistrictId, input.CategoryId, representative?.NameRaw,
                        input.HouseholdCode, input.MaintenanceFeeYen, input.GraveStatus, input.BuddhaCountOverride,
                        home.Value.LinkedDeceasedCount, input.PostalCodeRaw, input.NoteRaw);
                    families = families.Select(h => h.Id == home.Id ? row : h).ToArray();
                };
            };
        }
        if (current is not Member person || baseline is not Member original || person.RequiresConfirmation(original)) return null;
        var command = person.ForSave(Guid.Empty, User.UserId);
        PersonService.ValidateSave(command);
        return async (operation, ct) =>
        {
            var result = await Send(Permission.EditLedger, (b, t) => b.SendAsync(command with { OperationId = operation }, t), ct);
            return () =>
            {
                Rebase(person, result.Revision);
                var input = command.Input;
                people = people.Select(row => row.Id != person.Id ? row : row with
                {
                    NameRaw = input.NameRaw, ReadingRaw = input.ReadingRaw, PhoneRaw = input.PhoneRaw,
                    AddressRaw = input.AddressRaw, BirthDateRaw = input.BirthDate?.RawText,
                    Aliases = string.Join("・", command.Aliases.Select(alias => alias.TextRaw)),
                    Households = string.Join("・", command.Households.Select(link => names.GetValueOrDefault(link.HouseholdId)))
                }).ToArray();
                if (!filter.People) refreshList = true;
            };
        };
    }

    private void Rebase(RosterDraft saved, long revision)
    {
        baseline = saved.Rebase(revision);
        current = current!.Rebase(revision);
        refreshList |= filter.Text.Length != 0 || filter.District.HasValue || filter.Category.HasValue;
    }

    private async Task RefreshListAsync(CancellationToken ct)
    {
        if (refreshList) await ReadListAsync(filter, ct);
    }
}
