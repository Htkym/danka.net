using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;

namespace Danka.NET.Application.Ledger;

public sealed class PersonService
{
    private readonly WorkspaceExecutor executor;
    private readonly AuthenticationSession session;
    public PersonService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, TimeProvider? clock = null)
    {
        this.session = session;
        executor = new(transactions, session, clock ?? TimeProvider.System);
    }

    public ValueTask<LedgerSaveResult> SaveAsync(SavePerson request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateInput(request.Input);
        InputValidation.Text(request.Reason, "変更理由", 2048, request.ExpectedRevision != 0);
        if (request.LivingName is { } name) DharmaNames.Validate(name);
        LedgerValidation.Relations(request.Aliases, alias => alias.Id);
        LedgerValidation.Relations(request.Households, link => link.HouseholdId);
        foreach (var alias in request.Aliases)
        {
            if (!Enum.IsDefined(alias.Kind)) throw LedgerRelations.Invalid();
            InputValidation.Text(alias.TextRaw, "別名", 512, true); InputValidation.Text(alias.ReadingRaw, "別名の読み", 512);
        }
        if (request.Aliases.Select(alias => (alias.Kind, AliasKey(alias))).Distinct().Count() != request.Aliases.Count) throw LedgerRelations.Invalid();
        foreach (var link in request.Households) { InputValidation.Text(link.RelationshipRaw, "続柄", 512); InputValidation.Text(link.NoteRaw, "関係の備考", 4096); }
        var permission = request.LivingName is { Input: null } ? Permission.DeleteOrRestore : Permission.EditLedger;
        return executor.ExecuteAsync(request.OperationId, "Person.Save.v1", permission, request, SaveCoreAsync, cancellationToken);
    }

    public ValueTask<LedgerSaveResult> SetDeletedAsync(SetPersonDeleted request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        InputValidation.Text(request.Reason, "削除・復元理由", 2048, true);
        return executor.ExecuteAsync(request.OperationId, "Person.SetDeleted.v1", Permission.DeleteOrRestore, request, async (operation, input, token) =>
        {
            var repository = operation.Transaction.People;
            var row = await repository.FindPersonAsync(input.PersonId, token).ConfigureAwait(false);
            if (row is null || row.Revision != input.ExpectedRevision || input.ExpectedRevision < 1) throw LedgerValidation.Conflict();
            if (row.IsDeleted == input.Deleted) throw new UseCaseException("STATE_UNCHANGED", "すでに指定した状態です。");
            if (input.Deleted && await repository.HasPersonDependenciesAsync(row.Id, token).ConfigureAwait(false))
                throw new UseCaseException("HAS_DEPENDENCIES", "有効な世帯・家系図・過去帳・関係者・墓所との関連があるため、この人物を削除できません。");
            operation.Audit(nameof(Person), row.Id, input.Deleted ? "Delete" : "Restore", input.Reason, new { before = row.IsDeleted, after = input.Deleted });
            row.IsDeleted = input.Deleted; row.DeletedAtUtc = input.Deleted ? operation.Time : null;
            row.DeletedByUserId = input.Deleted ? operation.ActorId : null; row.DeleteReason = input.Deleted ? input.Reason : null;
            return new LedgerSaveResult(row.Id, checked(input.ExpectedRevision + 1), operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<IReadOnlyList<PersonListRow>> ListAsync(string? search = null, Guid? householdId = null, bool deleted = false, int? take = null, CancellationToken cancellationToken = default)
    {
        var key = InputValidation.Search(search, take);
        return executor.ReadAsync(deleted ? Permission.DeleteOrRestore : Permission.Read, (transaction, token) =>
            transaction.People.ListPersonAsync(key, householdId, deleted, take, token), cancellationToken);
    }

    public ValueTask<PersonDetails?> GetAsync(Guid id, CancellationToken cancellationToken = default, bool deleted = false) => executor.ReadAsync<PersonDetails?>(deleted ? Permission.DeleteOrRestore : Permission.Read, async (transaction, token) =>
    {
        var person = await transaction.People.FindPersonAsync(id, token).ConfigureAwait(false);
        if (person is null || person.IsDeleted != deleted) return null;
        var details = (await DetailsAsync(transaction.People, [person], token).ConfigureAwait(false))[0];
        var death = await transaction.People.DeathForPersonAsync(id, token).ConfigureAwait(false);
        return details with
        {
            Death = death, HasDeathRecord = death is not null || await transaction.People.HasDeceasedAsync(id, Guid.Empty, token).ConfigureAwait(false),
            DharmaNames = await DharmaNames.HistoryAsync(transaction.People, id, token).ConfigureAwait(false)
        };
    }, cancellationToken);

    public ValueTask<IReadOnlyList<PersonDetails>> SearchAsync(string? search = null, Guid? householdId = null, bool deleted = false, int skip = 0, int take = 100, CancellationToken cancellationToken = default)
    {
        var key = InputValidation.Search(search, take, skip, LedgerRelations.Invalid);
        return executor.ReadAsync<IReadOnlyList<PersonDetails>>(deleted ? Permission.DeleteOrRestore : Permission.Read, async (transaction, token) =>
        {
            var rows = await transaction.People.SearchPeopleAsync(key, householdId, deleted, skip, take, token).ConfigureAwait(false);
            return await DetailsAsync(transaction.People, rows, token).ConfigureAwait(false);
        }, cancellationToken);
    }

    internal async ValueTask<LedgerSaveResult> SaveCoreAsync(WorkspaceOperation operation, SavePerson request, CancellationToken token)
    {
        if (request.PersonId == Guid.Empty || request.ExpectedRevision < 0) throw LedgerRelations.Invalid();
        var repository = operation.Transaction.People;
        var existing = await repository.FindPersonAsync(request.PersonId, token).ConfigureAwait(false);
        if (request.ExpectedRevision == 0 ? existing is not null : existing is null || existing.Revision != request.ExpectedRevision) throw LedgerValidation.Conflict();
        if (existing?.IsDeleted == true) throw new UseCaseException("RECORD_DELETED", "この人物は削除されています。管理者による復元が必要です。");
        if (request.LivingName is { } change)
            await DharmaNames.SaveLivingAsync(operation, request.PersonId, change, request.Reason, token).ConfigureAwait(false);
        var person = Store(operation, request.PersonId, request.Input, request.Reason, existing);

        await LedgerRelations.ApplyAsync(operation, request.Aliases, await repository.AliasesAsync([person.Id], token).ConfigureAwait(false), value => value.Id,
            (_, _) => ValueTask.CompletedTask,
            value => new PersonSearchAlias { Id = value.Id, PersonId = person.Id, Kind = value.Kind, TextRaw = value.TextRaw, ReadingRaw = value.ReadingRaw, SearchKey = AliasKey(value) },
            (row, value) => { row.Kind = value.Kind; row.TextRaw = value.TextRaw; row.ReadingRaw = value.ReadingRaw; row.SearchKey = AliasKey(value); },
            repository.Add, RequireRemoval, request.Reason, token).ConfigureAwait(false);
        await LedgerRelations.ApplyAsync(operation, request.Households, await repository.PersonHouseholdsAsync([person.Id], token).ConfigureAwait(false), value => value.Id,
            async (value, ct) => { if ((await operation.Transaction.Households.FindAsync(value.HouseholdId, ct).ConfigureAwait(false)) is not { IsDeleted: false }) throw LedgerRelations.Invalid(); },
            value => new PersonHouseholdLink { Id = value.Id, PersonId = person.Id, HouseholdId = value.HouseholdId, RelationshipRaw = value.RelationshipRaw, NoteRaw = value.NoteRaw },
            (row, value) => { if (row.HouseholdId != value.HouseholdId) throw LedgerRelations.Invalid(); row.RelationshipRaw = value.RelationshipRaw; row.NoteRaw = value.NoteRaw; },
            repository.Add, RequireRemoval, request.Reason, token,
            async (row, ct) => { if (await repository.IsRepresentativeAsync(person.Id, row.HouseholdId, ct).ConfigureAwait(false)) throw new UseCaseException("REPRESENTATIVE_LINK_REQUIRED", "世帯の代表者を変更してから、その世帯との関係を解除してください。"); }).ConfigureAwait(false);
        return new(person.Id, checked(request.ExpectedRevision + 1), operation.ResultContentSequence);
    }

    internal static void ValidateInput(PersonInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ValidationGuard.EnsureValid(PersonInputValidator.ValidateFirst(input));
        LedgerValidation.DateText(input.BirthDate);
    }

    internal static Person Store(WorkspaceOperation operation, Guid id, PersonInput input, string? reason = null, Person? existing = null)
    {
        var repository = operation.Transaction.People;
        var before = existing is null ? null : LedgerMappingProfileMaps.MapToPersonInput(existing);
        var person = existing ?? new Person { Id = id };
        person.NameRaw = input.NameRaw; person.ReadingRaw = input.ReadingRaw;
        person.SearchKey = SearchText.Normalize(input.NameRaw) + "\n" + SearchText.Normalize(input.ReadingRaw);
        person.PostalCodeRaw = input.PostalCodeRaw; person.AddressRaw = input.AddressRaw; person.PhoneRaw = input.PhoneRaw; person.NoteRaw = input.NoteRaw;
        person.BirthDate = LedgerValidation.Date(input.BirthDate, person.BirthDate, operation);
        if (existing is null) repository.Add(person); else repository.Update(person);
        operation.Audit(nameof(Person), person.Id, existing is null ? "Create" : "Update", reason, new { before, after = LedgerMappingProfileMaps.MapToPersonInput(person) });
        return person;
    }

    private void RequireRemoval() => session.Capture(Permission.DeleteOrRestore);
    private static string AliasKey(SearchAliasInput value) => SearchText.Normalize(value.TextRaw) + "\n" + SearchText.Normalize(value.ReadingRaw);
    private static async ValueTask<PersonDetails[]> DetailsAsync(IPeopleRepository repository, IReadOnlyList<Person> rows, CancellationToken token)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(p => p.Id).ToArray();
        var aliases = (await repository.AliasesAsync(ids, token).ConfigureAwait(false)).ToLookup(a => a.PersonId);
        var homes = (await repository.PersonHouseholdsAsync(ids, token).ConfigureAwait(false)).ToLookup(l => l.PersonId);
        return rows.Select(row => new PersonDetails(row.Id, row.Revision, LedgerMappingProfileMaps.MapToPersonInput(row),
            aliases[row.Id].Select(LedgerMappingProfileMaps.MapToSearchAliasInput).ToArray(),
            homes[row.Id].Select(LedgerMappingProfileMaps.MapToHouseholdRelationInput).ToArray(), row.IsDeleted)).ToArray();
    }
}
