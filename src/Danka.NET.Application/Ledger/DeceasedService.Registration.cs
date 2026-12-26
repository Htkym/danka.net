using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Ledger;

public sealed partial class DeceasedService
{
    public ValueTask<DeathSubject> DeathSubjectAsync(Guid personId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Permission.EditLedger, async (transaction, token) =>
        {
            var repository = transaction.People;
            var person = await repository.FindPersonAsync(personId, token).ConfigureAwait(false);
            if (person is not { IsDeleted: false }) throw LedgerRelations.Invalid();
            if (await repository.HasDeceasedAsync(personId, Guid.Empty, token).ConfigureAwait(false))
                throw new UseCaseException("DECEASED_ALREADY_EXISTS", "この人物の過去帳はすでにあります。既存の記録を編集または復元してください。");
            var name = await repository.CurrentDharmaNameAsync(personId, token).ConfigureAwait(false);
            var memberships = await repository.DeathMembershipsAsync(personId, token).ConfigureAwait(false);
            return new DeathSubject(personId, person.Revision, person.NameRaw, person.ReadingRaw, person.BirthDate, name?.NameRaw, name?.ReadingRaw, memberships);
        }, cancellationToken);

    public ValueTask<LedgerSaveResult> RegisterDeathAsync(RegisterDeath request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateSave(request.Record);
        var record = request.Record;
        if (record.ExpectedRevision != 0 || request.ExpectedPersonRevision < 0 ||
            record.RelatedPeople.Any(link => link.RelatedPersonId == record.Input.PersonId)) throw LedgerRelations.Invalid();
        if (request.ExpectedPersonRevision == 0) PersonService.ValidateInput(TranscribedPerson(record.Input));
        LedgerValidation.Relations(request.Replacements, change => change.HouseholdId);
        if (request.Interment is not null) BurialService.ValidatePlacement(request.Interment);
        return executor.ExecuteAsync(record.OperationId, "Deceased.Register.v1", Permission.EditLedger, request, RegisterCoreAsync, cancellationToken);
    }

    private async ValueTask<LedgerSaveResult> RegisterCoreAsync(WorkspaceOperation operation, RegisterDeath request, CancellationToken token)
    {
        var repository = operation.Transaction.People;
        var record = request.Record;
        var personId = record.Input.PersonId;
        var person = await repository.FindPersonAsync(personId, token).ConfigureAwait(false);
        var replacements = request.Replacements.ToDictionary(change => change.HouseholdId);
        if (request.ExpectedPersonRevision == 0)
        {
            if (person is not null) throw LedgerValidation.Conflict();
            PersonService.Store(operation, personId, TranscribedPerson(record.Input), "過去帳から転記");
        }
        else
        {
            if (person is not { IsDeleted: false } || person.Revision != request.ExpectedPersonRevision) throw LedgerValidation.Conflict();
            var links = record.Households.ToDictionary(link => link.HouseholdId);
            foreach (var membership in await repository.DeathMembershipsAsync(personId, token).ConfigureAwait(false))
            {
                var homeId = membership.HouseholdId;
                links.TryAdd(homeId, new(Guid.NewGuid(), homeId, membership.RelationshipRaw));
                if (!membership.IsRepresentative) continue;
                if (!replacements.Remove(homeId, out var change))
                    throw SuccessorRequired();
                await ReplaceRepresentativeAsync(operation, change, personId, token).ConfigureAwait(false);
            }
            if (links.Count > 200) throw LedgerRelations.Invalid();
            record = record with { Households = links.Values.ToArray() };
            if (string.IsNullOrWhiteSpace(record.Input.DharmaNameRaw) &&
                await repository.CurrentDharmaNameAsync(personId, token).ConfigureAwait(false) is { } current)
                record = record with { Input = record.Input with { DharmaNameRaw = current.NameRaw, DharmaReadingRaw = current.ReadingRaw } };
        }
        if (replacements.Count != 0) throw LedgerValidation.Conflict();
        var result = await SaveCoreAsync(operation, record, token).ConfigureAwait(false);
        if (request.Interment is { } destination)
        {
            if (destination.Date is { } date) BurialService.ValidateOrder(record.Input.DeathDate, date);
            await BurialService.PlaceAsync(operation, Guid.NewGuid(), result.Id, destination, EntryKind.Baseline, null,
                "逝去に伴う納骨", token).ConfigureAwait(false);
        }
        return result;
    }

    private static async ValueTask ReplaceRepresentativeAsync(WorkspaceOperation operation, RepresentativeChange change, Guid previous, CancellationToken token)
    {
        var homes = operation.Transaction.Households;
        var home = await homes.FindAsync(change.HouseholdId, token).ConfigureAwait(false);
        if (home is not { IsDeleted: false } || home.RepresentativePersonId != previous || change.ExpectedRevision != home.Revision)
            throw LedgerValidation.Conflict();
        if (change.PersonId == previous || !await homes.IsActivePersonAsync(change.PersonId, token).ConfigureAwait(false) ||
            await operation.Transaction.People.HasDeceasedAsync(change.PersonId, Guid.Empty, token).ConfigureAwait(false))
            throw new UseCaseException("SUCCESSOR_INVALID", "新代表者には存命の人物を指定してください。");
        const string reason = "逝去に伴う代表者変更";
        home.RepresentativePersonId = change.PersonId;
        homes.Update(home);
        await HouseholdService.EnsureRepresentativeLinkAsync(operation, home.Id, change.PersonId, reason, token).ConfigureAwait(false);
        operation.Audit(nameof(Household), home.Id, "ChangeRepresentative", reason,
            new { before = new { RepresentativePersonId = previous }, after = new { home.RepresentativePersonId } });
    }

    private static UseCaseException SuccessorRequired() =>
        new("SUCCESSOR_REQUIRED", "故人が代表者の世帯には新しい代表者を指定してください。");

    private static PersonInput TranscribedPerson(DeceasedInput input) => new(input.SecularNameRaw, input.SecularReadingRaw);
}
