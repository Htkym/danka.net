using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Burial;

public sealed partial class BurialService
{
    public ValueTask<IReadOnlyList<IntermentHistoryItem>> HistoryAsync(Guid deceasedId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Permission.Read, async (transaction, token) =>
        {
            if (deceasedId == Guid.Empty || (await transaction.People.FindDeceasedAsync(deceasedId, token).ConfigureAwait(false)) is not { IsDeleted: false }) throw Invalid();
            return await transaction.Burials.HistoryAsync(deceasedId, token).ConfigureAwait(false);
        }, cancellationToken);

    public ValueTask<LedgerSaveResult> SucceedRightAsync(SucceedBurialRight request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Successor);
        InputValidation.Text(request.Reason, "承継理由", 2048, true);
        InputValidation.Text(request.Successor.ContactNoteRaw, "連絡先の備考", 4096);
        LedgerValidation.DateText(request.Successor.KnownSince);
        return executor.ExecuteAsync(request.OperationId, "BurialRight.Succeed.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var prior = await CurrentRightAsync(repository, input.RecordId, input.PredecessorId, input.ExpectedRevision, token).ConfigureAwait(false);
            var next = input.Successor;
            if (next.BurialSpaceId != prior.BurialSpaceId) throw Invalid();
            if (next.HouseholdId == prior.HouseholdId && next.HolderPersonId == prior.HolderPersonId)
                throw new UseCaseException("RIGHT_UNCHANGED", "承継先の世帯または使用者を変更してください。");
            await RequireUsableSpaceAsync(repository, prior.BurialSpaceId, token).ConfigureAwait(false);
            await RequireHolderAsync(operation.Transaction, next, token).ConfigureAwait(false);
            var date = TransitionDate(next.KnownSince, prior.KnownSince, operation);
            var successor = new BurialRight
            {
                Id = input.RecordId, BurialSpaceId = prior.BurialSpaceId, HouseholdId = next.HouseholdId, HolderPersonId = next.HolderPersonId,
                ContactPersonId = next.ContactPersonId, ContactNoteRaw = next.ContactNoteRaw, KnownSince = date with { },
                PredecessorId = prior.Id, EntryKind = EntryKind.Succession
            };
            return EndRight(operation, prior, successor, date, input.Reason);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> RelinquishRightAsync(RelinquishBurialRight request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        InputValidation.Text(request.Reason, "返還理由", 2048, true);
        LedgerValidation.DateText(request.Date);
        if (request.NewUsage is not (UsageStatus.Vacant or UsageStatus.UnderMaintenance)) throw Invalid();
        return executor.ExecuteAsync(request.OperationId, "BurialRight.Relinquish.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var prior = await CurrentRightAsync(repository, input.RecordId, input.PredecessorId, input.ExpectedRevision, token).ConfigureAwait(false);
            var space = await RequireUsableSpaceAsync(repository, prior.BurialSpaceId, token).ConfigureAwait(false);
            if (space.Revision != input.ExpectedSpaceRevision) throw Conflict();
            if (await repository.HasOccupantsAsync(space.Id, token, prior.Id).ConfigureAwait(false))
                throw new UseCaseException("SPACE_OCCUPIED", "ほかの使用権または現在の納骨記録があります。返還前に確認してください。");
            var date = TransitionDate(input.Date, prior.KnownSince, operation);
            var returned = new BurialRight
            {
                Id = input.RecordId, BurialSpaceId = space.Id, HouseholdId = prior.HouseholdId, HolderPersonId = prior.HolderPersonId,
                PredecessorId = prior.Id, EntryKind = EntryKind.Relinquished, Status = CurrentRecordStatus.Historical, EndedOn = date with { }
            };
            ChangeUsage(operation, space, input.NewUsage, input.Reason);
            return EndRight(operation, prior, returned, date, input.Reason);
        }, cancellationToken);
    }

    private static async ValueTask<BurialRight> CurrentRightAsync(IBurialRepository repository, Guid id, Guid previousId, long revision, CancellationToken token)
    {
        CheckRevision(id, 0, await repository.FindRightAsync(id, token).ConfigureAwait(false));
        var prior = await repository.FindRightAsync(previousId, token).ConfigureAwait(false);
        if (prior is not { Status: CurrentRecordStatus.Current } || prior.Revision != revision) throw Conflict();
        return prior;
    }

    private static LedgerSaveResult EndRight(WorkspaceOperation operation, BurialRight prior, BurialRight next, HistoricalDate date, string reason)
    {
        operation.Audit(nameof(BurialRight), prior.Id, "EndRight", reason,
            new { before = prior.Status, after = CurrentRecordStatus.Historical, EndedOn = date, successorId = next.Id });
        prior.Status = CurrentRecordStatus.Historical;
        prior.EndedOn = date;
        operation.Transaction.Burials.Add(next);
        operation.Audit(nameof(BurialRight), next.Id, next.EntryKind.ToString(), reason, new { after = next });
        return new(next.Id, 1, operation.ResultContentSequence);
    }

    public ValueTask<LedgerSaveResult> TransferIntermentAsync(TransferInterment request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Destination);
        if (request.Action is not (EntryKind.Split or EntryKind.Reburial)) throw Invalid();
        InputValidation.Text(request.Reason, "分骨・改葬の理由", 2048, true);
        ValidatePlacement(request.Destination);
        return executor.ExecuteAsync(request.OperationId, "Interment.Transfer.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            var source = await repository.FindIntermentAsync(input.PredecessorId, token).ConfigureAwait(false);
            if (source is not { Status: CurrentRecordStatus.Current } || source.Revision != input.ExpectedRevision) throw Conflict();
            if (source.BurialSpaceId == input.Destination.SpaceId)
                throw new UseCaseException("SAME_SPACE", "元の区画と異なる納骨先を指定してください。");
            var date = TransitionDate(input.Destination.Date, source.IntermentDate, operation);
            if (input.Action == EntryKind.Reburial)
            {
                operation.Audit(nameof(IntermentRecord), source.Id, "EndInterment", input.Reason,
                    new { before = source.Status, after = CurrentRecordStatus.Historical, EndedOn = date, successorId = input.RecordId });
                source.Status = CurrentRecordStatus.Historical;
                source.EndedOn = date with { };
            }
            return await PlaceAsync(operation, input.RecordId, source.DeceasedRecordId, input.Destination with { Date = date },
                input.Action, source, input.Reason, token).ConfigureAwait(false);
        }, cancellationToken);
    }

    internal static void ValidatePlacement(BurialPlacement destination)
    {
        if (destination.SpaceId == Guid.Empty || destination.ExpectedRevision < 1) throw Invalid();
        LedgerValidation.DateText(destination.Date);
        InputValidation.Text(destination.NoteRaw, "納骨の備考", 16384);
    }

    internal static async ValueTask<LedgerSaveResult> PlaceAsync(WorkspaceOperation operation, Guid id, Guid deceasedId,
        BurialPlacement destination, EntryKind entry, IntermentRecord? source, string reason, CancellationToken token)
    {
        var repository = operation.Transaction.Burials;
        CheckRevision(id, 0, await repository.FindIntermentAsync(id, token).ConfigureAwait(false));
        var space = await repository.FindSpaceAsync(destination.SpaceId, token).ConfigureAwait(false);
        if (space is not { IsDeleted: false } || space.Revision != destination.ExpectedRevision) throw Conflict();
        if (space.UsageStatus == UsageStatus.UnderMaintenance) throw UnderMaintenance();
        if (await repository.HasCurrentIntermentAsync(deceasedId, null, token, space.Id).ConfigureAwait(false))
            throw new UseCaseException("INTERMENT_ALREADY_EXISTS", "この区画には同じ故人の納骨記録があります。");
        if (space.UsageStatus == UsageStatus.Vacant) ChangeUsage(operation, space, UsageStatus.InUse, reason);
        var item = new IntermentRecord
        {
            Id = id, BurialSpaceId = space.Id, DeceasedRecordId = deceasedId, EntryKind = entry, PredecessorId = source?.Id,
            IntermentKind = entry == EntryKind.Split ? IntermentKind.Split : KindFor(space, source),
            IntermentDate = LedgerValidation.Date(destination.Date, null, operation), NoteRaw = destination.NoteRaw
        };
        repository.Add(item);
        operation.Audit(nameof(IntermentRecord), id, entry.ToString(), reason, new { after = item });
        return new(id, 1, operation.ResultContentSequence);
    }

    private static IntermentKind KindFor(BurialSpace space, IntermentRecord? source) =>
        source?.IntermentKind == IntermentKind.Split ? IntermentKind.Split :
        space.Kind == BurialSpaceKind.CollectiveSpace ? IntermentKind.Collective : IntermentKind.Main;

    private static void ChangeUsage(WorkspaceOperation operation, BurialSpace space, UsageStatus usage, string reason)
    {
        operation.Audit(nameof(BurialSpace), space.Id, "ChangeUsage", reason, new { before = space.UsageStatus, after = usage });
        space.UsageStatus = usage;
        operation.Transaction.Burials.Update(space);
    }

    private static HistoricalDate TransitionDate(HistoricalDate? date, HistoricalDate? since, WorkspaceOperation operation)
    {
        var value = LedgerValidation.Date(date, null, operation);
        if (value is null || (value.GregorianYear is null && string.IsNullOrWhiteSpace(value.RawText)))
            throw new UseCaseException("DATE_REQUIRED", "異動日を入力してください。不詳の場合は原記載を残してください。");
        ValidateOrder(since, value);
        return value;
    }

    internal static void ValidateOrder(HistoricalDate? since, HistoricalDate value)
    {
        if (value.GregorianYear < since?.GregorianYear ||
            value.GregorianYear is not null && value.GregorianYear == since?.GregorianYear &&
            (value.Month < since.Month || value.Month == since.Month && value.Day < since.Day))
            throw new UseCaseException("DATE_ORDER", "後の日付が元の記録より前です。入力を確認してください。");
    }

    private static UseCaseException UnderMaintenance() => new("SPACE_MAINTENANCE", "整備中の区画は使用できません。");
}
