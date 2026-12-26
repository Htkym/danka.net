using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Burial;

public sealed partial class BurialService
{
    public ValueTask<LedgerSaveResult> RecordRightAsync(RecordBurialRight request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Input);
        InputValidation.Text(request.Input.ContactNoteRaw, "連絡先の備考", 4096);
        InputValidation.Text(request.Reason, "訂正理由", 2048, request.CorrectsRecordId.HasValue);
        LedgerValidation.DateText(request.Input.KnownSince);
        return executor.ExecuteAsync(request.OperationId, "BurialRight.Record.v1", request.CorrectsRecordId.HasValue ? Permission.DeleteOrRestore : Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            CheckRevision(input.RecordId, 0, await repository.FindRightAsync(input.RecordId, token).ConfigureAwait(false));
            var value = input.Input;
            await RequireUsableSpaceAsync(repository, value.BurialSpaceId, token).ConfigureAwait(false);
            await RequireHolderAsync(operation.Transaction, value, token).ConfigureAwait(false);
            BurialRight? prior = null;
            if (input.CorrectsRecordId is { } previousId)
            {
                prior = await repository.FindRightAsync(previousId, token).ConfigureAwait(false);
                if (prior is null || prior.Id == input.RecordId || prior.Status != CurrentRecordStatus.Current || input.ExpectedCorrectedRevision < 1 || prior.Revision != input.ExpectedCorrectedRevision) throw Conflict();
                operation.Audit(nameof(BurialRight), prior.Id, "VoidForCorrection", input.Reason, new { before = prior.Status, after = CurrentRecordStatus.Voided, replacementId = input.RecordId });
                prior.Status = CurrentRecordStatus.Voided;
            }
            else if (input.ExpectedCorrectedRevision != 0) throw Invalid();
            var row = new BurialRight
            {
                Id = input.RecordId, BurialSpaceId = value.BurialSpaceId, HouseholdId = value.HouseholdId, HolderPersonId = value.HolderPersonId,
                ContactPersonId = value.ContactPersonId, ContactNoteRaw = value.ContactNoteRaw,
                KnownSince = LedgerValidation.Date(value.KnownSince, prior?.KnownSince, operation),
                EntryKind = prior is null ? EntryKind.Baseline : EntryKind.Correction, Status = CurrentRecordStatus.Current,
                CorrectsRecordId = prior?.Id, CorrectionReason = prior is null ? null : input.Reason
            };
            repository.Add(row); operation.Audit(nameof(BurialRight), row.Id, prior is null ? "RecordBaseline" : "RecordCorrection", input.Reason, row);
            return new LedgerSaveResult(row.Id, 1, operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> RecordIntermentAsync(RecordInterment request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Input);
        InputValidation.Text(request.Input.NoteRaw, "納骨の備考", 16384); LedgerValidation.DateText(request.Input.IntermentDate);
        InputValidation.Text(request.Reason, "訂正理由", 2048, request.CorrectsRecordId.HasValue);
        return executor.ExecuteAsync(request.OperationId, "Interment.Record.v1", request.CorrectsRecordId.HasValue ? Permission.DeleteOrRestore : Permission.EditLedger, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.Burials;
            CheckRevision(input.RecordId, 0, await repository.FindIntermentAsync(input.RecordId, token).ConfigureAwait(false));
            var value = input.Input;
            var space = await RequireUsableSpaceAsync(repository, value.BurialSpaceId, token).ConfigureAwait(false);
            if ((await operation.Transaction.People.FindDeceasedAsync(value.DeceasedRecordId, token).ConfigureAwait(false)) is not { IsDeleted: false }) throw Invalid();
            IntermentRecord? prior = null;
            if (input.CorrectsRecordId is { } previousId)
            {
                prior = await repository.FindIntermentAsync(previousId, token).ConfigureAwait(false);
                if (prior is null || prior.Id == input.RecordId || prior.Status != CurrentRecordStatus.Current || input.ExpectedCorrectedRevision < 1 || prior.Revision != input.ExpectedCorrectedRevision) throw Conflict();
            }
            else if (input.ExpectedCorrectedRevision != 0) throw Invalid();
            if (prior is not null && prior.DeceasedRecordId != value.DeceasedRecordId &&
                (prior.EntryKind != EntryKind.Baseline || (await repository.HistoryAsync(prior.DeceasedRecordId, token).ConfigureAwait(false)).Any(item => item.PredecessorId == prior.Id)))
                throw Invalid();
            if (await repository.HasCurrentIntermentAsync(value.DeceasedRecordId, prior?.Id, token,
                prior?.DeceasedRecordId == value.DeceasedRecordId ? value.BurialSpaceId : null).ConfigureAwait(false))
                throw new UseCaseException("INTERMENT_ALREADY_EXISTS", "現在の納骨記録があります。分骨・改葬は移動元の記録から登録してください。");
            if (prior is not null)
            {
                operation.Audit(nameof(IntermentRecord), prior.Id, "VoidForCorrection", input.Reason, new { before = prior.Status, after = CurrentRecordStatus.Voided, replacementId = input.RecordId });
                prior.Status = CurrentRecordStatus.Voided;
            }
            var row = new IntermentRecord
            {
                Id = input.RecordId, DeceasedRecordId = value.DeceasedRecordId, BurialSpaceId = value.BurialSpaceId,
                IntermentKind = KindFor(space, prior),
                IntermentDate = LedgerValidation.Date(value.IntermentDate, prior?.IntermentDate, operation), NoteRaw = value.NoteRaw,
                EntryKind = prior is null ? EntryKind.Baseline : EntryKind.Correction, Status = CurrentRecordStatus.Current,
                CorrectsRecordId = prior?.Id, CorrectionReason = prior is null ? null : input.Reason
            };
            repository.Add(row); operation.Audit(nameof(IntermentRecord), row.Id, prior is null ? "RecordBaseline" : "RecordCorrection", input.Reason, row);
            return new LedgerSaveResult(row.Id, 1, operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> VoidRightAsync(VoidBurialRight request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); InputValidation.Text(request.Reason, "無効化の理由", 2048, true);
        return executor.ExecuteAsync(request.OperationId, "BurialRight.Void.v1", Permission.DeleteOrRestore, request, async (operation, input, token) =>
        {
            var row = await operation.Transaction.Burials.FindRightAsync(input.RecordId, token).ConfigureAwait(false);
            if (row is null || row.Revision != input.ExpectedRevision || input.ExpectedRevision < 1 || row.Status != CurrentRecordStatus.Current) throw Conflict();
            operation.Audit(nameof(BurialRight), row.Id, "Void", input.Reason, new { before = row.Status, after = CurrentRecordStatus.Voided });
            row.Status = CurrentRecordStatus.Voided;
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> VoidIntermentAsync(VoidInterment request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); InputValidation.Text(request.Reason, "無効化の理由", 2048, true);
        return executor.ExecuteAsync(request.OperationId, "Interment.Void.v1", Permission.DeleteOrRestore, request, async (operation, input, token) =>
        {
            var row = await operation.Transaction.Burials.FindIntermentAsync(input.RecordId, token).ConfigureAwait(false);
            if (row is null || row.Revision != input.ExpectedRevision || input.ExpectedRevision < 1 || row.Status != CurrentRecordStatus.Current) throw Conflict();
            operation.Audit(nameof(IntermentRecord), row.Id, "Void", input.Reason, new { before = row.Status, after = CurrentRecordStatus.Voided });
            row.Status = CurrentRecordStatus.Voided;
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    private static async ValueTask RequireHolderAsync(IWorkspaceTransaction transaction, BurialRightInput value, CancellationToken token)
    {
        if (value.HouseholdId is null && value.HolderPersonId is null) throw Invalid();
        if (value.HouseholdId is { } household && (await transaction.Households.FindAsync(household, token).ConfigureAwait(false)) is not { IsDeleted: false }) throw Invalid();
        foreach (var person in new[] { value.HolderPersonId, value.ContactPersonId }.OfType<Guid>())
            if ((await transaction.People.FindPersonAsync(person, token).ConfigureAwait(false)) is not { IsDeleted: false }) throw Invalid();
    }

    private static async ValueTask<BurialSpace> RequireUsableSpaceAsync(IBurialRepository repository, Guid id, CancellationToken token)
    {
        var space = await repository.FindSpaceAsync(id, token).ConfigureAwait(false);
        if (space is null || space.IsDeleted) throw Invalid();
        if (space.UsageStatus == UsageStatus.UnderMaintenance) throw UnderMaintenance();
        if (space.UsageStatus == UsageStatus.Vacant)
            throw new UseCaseException("SPACE_VACANT", "空きと記録されている区画です。使用状況を確認して訂正してから登録してください。");
        return space;
    }
}
