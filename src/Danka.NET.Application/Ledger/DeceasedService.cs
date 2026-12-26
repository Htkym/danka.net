using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;

namespace Danka.NET.Application.Ledger;

public sealed partial class DeceasedService
{
    private readonly WorkspaceExecutor executor;
    private readonly AuthenticationSession session;
    public DeceasedService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, TimeProvider? clock = null)
    {
        this.session = session;
        executor = new(transactions, session, clock ?? TimeProvider.System);
    }

    public ValueTask<LedgerSaveResult> SaveAsync(SaveDeceased request, CancellationToken cancellationToken = default)
    {
        ValidateSave(request);
        return executor.ExecuteAsync(request.OperationId, "Deceased.Save.v1", Permission.EditLedger, request, async (operation, input, token) =>
        {
            if (input.ExpectedRevision == 0 &&
                (await operation.Transaction.People.DeathMembershipsAsync(input.Input.PersonId, token).ConfigureAwait(false)).Any(link => link.IsRepresentative))
                throw SuccessorRequired();
            return await SaveCoreAsync(operation, input, token).ConfigureAwait(false);
        }, cancellationToken);
    }

    public ValueTask<IReadOnlyList<DeceasedListRow>> ListAsync(string? search = null, Guid? householdId = null, bool deleted = false, int? take = null, CancellationToken cancellationToken = default)
    {
        InputValidation.Text(search, "検索語", 1024);
        if (take is < 1 or > 100) throw new UseCaseException("VALIDATION_FAILED", "一覧の表示範囲を確認してください。");
        var key = Danka.NET.Domain.Text.SearchText.Normalize(search);
        return executor.ReadAsync(deleted ? Permission.DeleteOrRestore : Permission.Read, (transaction, token) =>
            transaction.People.ListDeceasedAsync(key, householdId, deleted, take, token), cancellationToken);
    }

    private static void ValidateSave(SaveDeceased request)
    {
        ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Input);
        var input = request.Input;
        ValidateInput(input);
        InputValidation.Text(request.Reason, "変更理由", 2048, request.ExpectedRevision != 0);
        if (input.PersonId == Guid.Empty) throw LedgerRelations.Invalid();
        LedgerValidation.Relations(request.Households, value => value.HouseholdId);
        LedgerValidation.Relations(request.RelatedPeople, value => value.RelatedPersonId);
        foreach (var link in request.Households) { InputValidation.Text(link.RelationshipRaw, "家との関係", 512); InputValidation.Text(link.NoteRaw, "関係の備考", 4096); }
        foreach (var link in request.RelatedPeople)
        {
            InputValidation.Text(link.RelationshipRaw, "人物との関係", 512); InputValidation.Text(link.RoleLabelRaw, "役割", 512); InputValidation.Text(link.NoteRaw, "関係の備考", 4096);
        }
    }

    internal static void ValidateInput(DeceasedInput input)
    {
        InputValidation.Text(input.SecularNameRaw, "俗名", 512, true); InputValidation.Text(input.SecularReadingRaw, "俗名の読み", 512);
        InputValidation.Text(input.RecordedAgeLabel, "年齢の種別", 128); InputValidation.Text(input.RecordedAgeText, "年齢の原記載", 512);
        InputValidation.Text(input.NoteRaw, "備考", 16384); InputValidation.Text(input.DharmaNameRaw, "法名", 4096); InputValidation.Text(input.DharmaReadingRaw, "法名の読み", 4096);
        if (!string.IsNullOrEmpty(input.DharmaNameRaw) || !string.IsNullOrEmpty(input.DharmaReadingRaw))
            InputValidation.Text(input.DharmaNameRaw, "法名", 4096, true);
        LedgerValidation.DateText(input.DeathDate);
        if (input.DeathDate is null) throw LedgerRelations.Invalid();
    }

    public ValueTask<DeceasedDetails?> GetAsync(Guid id, CancellationToken cancellationToken = default, bool deleted = false) => executor.ReadAsync<DeceasedDetails?>(deleted ? Permission.DeleteOrRestore : Permission.Read, async (transaction, token) =>
    {
        var row = await transaction.People.FindDeceasedAsync(id, token).ConfigureAwait(false);
        return row is null || row.IsDeleted != deleted ? null : await DetailsAsync(transaction.People, row, token).ConfigureAwait(false);
    }, cancellationToken);

    public ValueTask<IReadOnlyList<DeceasedDetails>> SearchAsync(string? search = null, Guid? householdId = null, bool deleted = false, int skip = 0, int take = 100, CancellationToken cancellationToken = default)
    {
        InputValidation.Text(search, "検索語", 1024);
        if (skip < 0 || take is < 1 or > 100) throw LedgerRelations.Invalid();
        return executor.ReadAsync<IReadOnlyList<DeceasedDetails>>(deleted ? Permission.DeleteOrRestore : Permission.Read, async (transaction, token) =>
        {
            var rows = await transaction.People.SearchDeceasedAsync(SearchText.Normalize(search), householdId, deleted, skip, take, token).ConfigureAwait(false);
            var results = new List<DeceasedDetails>(rows.Count);
            // ponytail: bounded per-row relations; batch if measured list latency requires it.
            foreach (var row in rows) results.Add(await DetailsAsync(transaction.People, row, token).ConfigureAwait(false));
            return results;
        }, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> SetDeletedAsync(SetDeceasedDeleted request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request); InputValidation.Text(request.Reason, "削除・復元理由", 2048, true);
        return executor.ExecuteAsync(request.OperationId, "Deceased.SetDeleted.v1", Permission.DeleteOrRestore, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.People;
            var row = await repository.FindDeceasedAsync(input.DeceasedId, token).ConfigureAwait(false);
            if (row is null || row.Revision != input.ExpectedRevision || input.ExpectedRevision < 1) throw LedgerValidation.Conflict();
            if (row.IsDeleted == input.Deleted) throw new UseCaseException("STATE_UNCHANGED", "すでに指定した状態です。");
            if (input.Deleted && await repository.HasDeceasedDependenciesAsync(row.Id, token).ConfigureAwait(false))
                throw new UseCaseException("HAS_DEPENDENCIES", "有効な世帯・関係者・納骨先との関連があるため、この過去帳を削除できません。");
            if (!input.Deleted && (await repository.FindPersonAsync(row.PersonId, token).ConfigureAwait(false)) is not { IsDeleted: false }) throw LedgerRelations.Invalid();
            operation.Audit(nameof(DeceasedRecord), row.Id, input.Deleted ? "Delete" : "Restore", input.Reason, new { before = row.IsDeleted, after = input.Deleted });
            row.IsDeleted = input.Deleted; row.DeletedAtUtc = input.Deleted ? operation.Time : null;
            row.DeletedByUserId = input.Deleted ? operation.ActorId : null; row.DeleteReason = input.Deleted ? input.Reason : null;
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    private async ValueTask<LedgerSaveResult> SaveCoreAsync(WorkspaceOperation operation, SaveDeceased request, CancellationToken token)
    {
        if (request.DeceasedId == Guid.Empty || request.ExpectedRevision < 0) throw LedgerRelations.Invalid();
        var repository = operation.Transaction.People;
        var existing = await repository.FindDeceasedAsync(request.DeceasedId, token).ConfigureAwait(false);
        if (request.ExpectedRevision == 0 ? existing is not null : existing is null || existing.Revision != request.ExpectedRevision) throw LedgerValidation.Conflict();
        if (existing?.IsDeleted == true) throw new UseCaseException("RECORD_DELETED", "この過去帳は削除されています。管理者による復元が必要です。");
        var input = request.Input;
        if (existing is not null && existing.PersonId != input.PersonId) throw LedgerRelations.Invalid();
        if ((await repository.FindPersonAsync(input.PersonId, token).ConfigureAwait(false)) is not { IsDeleted: false }) throw LedgerRelations.Invalid();
        if (await repository.HasDeceasedAsync(input.PersonId, request.DeceasedId, token).ConfigureAwait(false))
            throw new UseCaseException("DECEASED_ALREADY_EXISTS", "この人物の過去帳はすでにあります。既存の記録を編集または復元してください。");
        var before = existing is null ? null : await DetailsAsync(repository, existing, token).ConfigureAwait(false);
        var row = existing ?? new DeceasedRecord { Id = request.DeceasedId, PersonId = input.PersonId };
        row.SecularNameRaw = input.SecularNameRaw; row.SecularReadingRaw = input.SecularReadingRaw;
        row.SecularSearchKey = SearchText.Normalize(input.SecularNameRaw) + "\n" + SearchText.Normalize(input.SecularReadingRaw);
        row.DeathDate = LedgerValidation.Date(input.DeathDate, existing?.DeathDate, operation)!;
        row.RecordedAgeLabel = input.RecordedAgeLabel; row.RecordedAgeText = input.RecordedAgeText; row.NoteRaw = input.NoteRaw;
        if (existing is null) repository.Add(row); else repository.Update(row);
        await LedgerRelations.ApplyAsync(operation, request.Households, await repository.DeceasedHouseholdsAsync(row.Id, token).ConfigureAwait(false), value => value.Id,
            async (value, ct) => { if ((await operation.Transaction.Households.FindAsync(value.HouseholdId, ct).ConfigureAwait(false)) is not { IsDeleted: false }) throw LedgerRelations.Invalid(); },
            value => new DeceasedHouseholdLink { Id = value.Id, DeceasedRecordId = row.Id, HouseholdId = value.HouseholdId, RelationshipRaw = value.RelationshipRaw, NoteRaw = value.NoteRaw },
            (link, value) => { if (link.HouseholdId != value.HouseholdId) throw LedgerRelations.Invalid(); link.RelationshipRaw = value.RelationshipRaw; link.NoteRaw = value.NoteRaw; },
            repository.Add, RequireRemoval, request.Reason, token).ConfigureAwait(false);
        await LedgerRelations.ApplyAsync(operation, request.RelatedPeople, await repository.DeceasedPeopleAsync(row.Id, token).ConfigureAwait(false), value => value.Id,
            async (value, ct) => { if ((await repository.FindPersonAsync(value.RelatedPersonId, ct).ConfigureAwait(false)) is not { IsDeleted: false }) throw LedgerRelations.Invalid(); },
            value => new DeceasedPersonLink { Id = value.Id, DeceasedRecordId = row.Id, RelatedPersonId = value.RelatedPersonId, RelationshipRaw = value.RelationshipRaw, RoleLabelRaw = value.RoleLabelRaw, NoteRaw = value.NoteRaw },
            (link, value) => { if (link.RelatedPersonId != value.RelatedPersonId) throw LedgerRelations.Invalid(); link.RelationshipRaw = value.RelationshipRaw; link.RoleLabelRaw = value.RoleLabelRaw; link.NoteRaw = value.NoteRaw; },
            repository.Add, RequireRemoval, request.Reason, token).ConfigureAwait(false);
        var name = await repository.CurrentDharmaNameAsync(row.PersonId, token).ConfigureAwait(false);
        var oldName = name is null ? null : new { name.NameRaw, name.ReadingRaw };
        if (string.IsNullOrWhiteSpace(input.DharmaNameRaw))
        {
            if (name is not null)
            {
                RequireRemoval(); InputValidation.Text(request.Reason, "法名の解除理由", 2048, true);
                name.Status = CurrentRecordStatus.Voided;
                operation.Audit(nameof(DharmaNameRecord), name.Id, "RemoveName", request.Reason, new { before = oldName });
            }
        }
        else
        {
            if (name is null) { name = new DharmaNameRecord { Id = Guid.NewGuid(), PersonId = row.PersonId }; repository.Add(name); }
            name.NameRaw = input.DharmaNameRaw; name.ReadingRaw = input.DharmaReadingRaw;
            name.SearchKey = SearchText.Normalize(input.DharmaNameRaw) + "\n" + SearchText.Normalize(input.DharmaReadingRaw);
            operation.Audit(nameof(DharmaNameRecord), name.Id, "SaveName", request.Reason, new { before = oldName, after = new { name.NameRaw, name.ReadingRaw } });
        }
        operation.Audit(nameof(DeceasedRecord), row.Id, existing is null ? "Create" : "Update", request.Reason, new { before = before?.Input, after = input with { DeathDate = row.DeathDate } });
        return new(row.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    private void RequireRemoval() => session.Capture(Permission.DeleteOrRestore);
    private static async ValueTask<DeceasedDetails> DetailsAsync(IPeopleRepository repository, DeceasedRecord row, CancellationToken token)
    {
        var name = await repository.CurrentDharmaNameAsync(row.PersonId, token).ConfigureAwait(false);
        var person = await repository.FindPersonAsync(row.PersonId, token).ConfigureAwait(false);
        return new(row.Id, row.Revision, new(row.PersonId, row.SecularNameRaw, row.DeathDate, row.SecularReadingRaw, row.RecordedAgeLabel, row.RecordedAgeText, row.NoteRaw, name?.NameRaw, name?.ReadingRaw),
            (await repository.DeceasedHouseholdsAsync(row.Id, token).ConfigureAwait(false)).Select(link => new HouseholdRelationInput(link.Id, link.HouseholdId, link.RelationshipRaw, link.NoteRaw)).ToArray(),
            (await repository.DeceasedPeopleAsync(row.Id, token).ConfigureAwait(false)).Select(link => new RelatedPersonInput(link.Id, link.RelatedPersonId, link.RelationshipRaw, link.RoleLabelRaw, link.NoteRaw)).ToArray(), person?.BirthDate, row.IsDeleted);
    }
}
