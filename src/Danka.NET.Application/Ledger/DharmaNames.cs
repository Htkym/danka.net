using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;

namespace Danka.NET.Application.Ledger;

public sealed record DharmaNameInput(string NameRaw, string? ReadingRaw = null, DharmaNameKind Kind = DharmaNameKind.Living,
    HistoricalDate? GrantedOn = null, string? NoteRaw = null)
{
    public override string ToString() => nameof(DharmaNameInput);
}

public sealed record LivingNameChange(Guid? ExpectedNameId, DharmaNameInput? Input)
{
    public override string ToString() => nameof(LivingNameChange);
}

public sealed record DharmaNameVersion(Guid Id, Guid? CorrectionOfId, CurrentRecordStatus Status, DateTimeOffset CreatedAtUtc,
    DharmaNameInput Input, string? ChangeReasonRaw)
{
    public override string ToString() => nameof(DharmaNameVersion);
}

internal static class DharmaNames
{
    internal static void Validate(LivingNameChange change)
    {
        if (change.ExpectedNameId == Guid.Empty || change.ExpectedNameId is null && change.Input is null)
            throw LedgerRelations.Invalid();
        if (change.Input is not { } input) return;
        ValidationGuard.EnsureValid(DharmaNameInputValidator.ValidateFirst(input));
        LedgerValidation.DateText(input.GrantedOn);
    }

    internal static async ValueTask<IReadOnlyList<DharmaNameVersion>> HistoryAsync(IPeopleRepository repository, Guid personId, CancellationToken token)
    {
        var rows = await repository.DharmaNamesAsync(personId, token).ConfigureAwait(false);
        if (rows.Count == 0) return [];
        var remaining = rows.ToDictionary(name => name.Id);
        var history = new List<DharmaNameVersion>(rows.Count);
        foreach (var head in rows.OrderBy(name => name.Status).ThenByDescending(name => name.CreatedAtUtc))
        {
            Guid? next = head.Id;
            while (next is { } id && remaining.Remove(id, out var name))
            {
                history.Add(new(name.Id, name.CorrectionOfId, name.Status, name.CreatedAtUtc, Input(name), name.ChangeReasonRaw));
                next = name.CorrectionOfId;
            }
        }
        return history;
    }

    internal static async ValueTask SaveLivingAsync(WorkspaceOperation operation, Guid personId, LivingNameChange change, CancellationToken token)
    {
        var repository = operation.Transaction.People;
        if (await repository.HasDeceasedAsync(personId, Guid.Empty, token).ConfigureAwait(false))
            throw new UseCaseException("DHARMA_DECEASED", "過去帳に登録済みの人物です。戒名・法名は過去帳から確認してください。");
        var current = await repository.CurrentDharmaNameAsync(personId, token).ConfigureAwait(false);
        if (current?.Id != change.ExpectedNameId) throw LedgerValidation.Conflict();
        await ReplaceAsync(operation, personId, current, change.Input, token).ConfigureAwait(false);
    }

    internal static async ValueTask<DeceasedInput> SaveDeceasedAsync(WorkspaceOperation operation, DeceasedInput input, bool creating,
        bool recordHistory, Action requireRemoval, CancellationToken token)
    {
        var current = await operation.Transaction.People.CurrentDharmaNameAsync(input.PersonId, token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(input.DharmaNameRaw))
        {
            if (current is null) return input;
            if (creating) return input with { DharmaNameRaw = current.NameRaw, DharmaReadingRaw = current.ReadingRaw };
            requireRemoval();
            await ReplaceAsync(operation, input.PersonId, current, null, token).ConfigureAwait(false);
            return input;
        }
        if (creating && current?.NameRaw == input.DharmaNameRaw && string.IsNullOrEmpty(input.DharmaReadingRaw))
            return input with { DharmaReadingRaw = current.ReadingRaw };
        var proposed = current?.NameRaw == input.DharmaNameRaw ? Input(current) with { ReadingRaw = input.DharmaReadingRaw }
            : new DharmaNameInput(input.DharmaNameRaw, input.DharmaReadingRaw, DharmaNameKind.Posthumous);
        if (!creating && !recordHistory && current is not null)
        {
            var before = Input(current);
            if (before.NameRaw != proposed.NameRaw || before.ReadingRaw != proposed.ReadingRaw)
            {
                current.NameRaw = proposed.NameRaw;
                current.ReadingRaw = proposed.ReadingRaw;
                current.SearchKey = SearchKey(proposed);
                operation.Audit(nameof(DharmaNameRecord), current.Id, "Update", new { before, after = Input(current) });
            }
        }
        else
            await ReplaceAsync(operation, input.PersonId, current, proposed, token).ConfigureAwait(false);
        return input;
    }

    private static string SearchKey(DharmaNameInput input) =>
        SearchText.Normalize(input.NameRaw) + "\n" + SearchText.Normalize(input.ReadingRaw);

    private static DharmaNameInput Input(DharmaNameRecord name) =>
        new(name.NameRaw, name.ReadingRaw, name.Kind, name.GrantedOn, name.NoteRaw);

    private static async ValueTask ReplaceAsync(WorkspaceOperation operation, Guid personId, DharmaNameRecord? current,
        DharmaNameInput? proposed, CancellationToken token)
    {
        var previous = current is null ? null : Input(current);
        if (proposed == previous) return;
        var repository = operation.Transaction.People;
        if (current is not null)
        {
            if (proposed is null)
            {
                current.Status = CurrentRecordStatus.Voided;
                operation.Audit(nameof(DharmaNameRecord), current.Id, "RemoveName", new { before = previous });
                return;
            }
            await repository.SupersedeDharmaNameAsync(current, token).ConfigureAwait(false);
            operation.Audit(nameof(DharmaNameRecord), current.Id, "SupersedeName", new { before = previous, current.Status });
        }
        if (proposed is null) return;
        var name = new DharmaNameRecord
        {
            Id = Guid.NewGuid(), PersonId = personId, CorrectionOfId = current?.Id, Status = CurrentRecordStatus.Current,
            NameRaw = proposed.NameRaw, ReadingRaw = proposed.ReadingRaw, Kind = proposed.Kind, NoteRaw = proposed.NoteRaw,
            GrantedOn = LedgerValidation.Date(proposed.GrantedOn, previous?.GrantedOn, operation),
            SearchKey = SearchKey(proposed)
        };
        repository.Add(name);
        operation.Audit(nameof(DharmaNameRecord), name.Id, "SaveName", new { personId, name.CorrectionOfId, before = previous, after = Input(name) });
    }
}
