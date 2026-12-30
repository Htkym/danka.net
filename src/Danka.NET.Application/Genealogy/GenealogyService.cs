using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Genealogy;

public sealed class GenealogyService(IWorkspaceTransactionFactory transactions, AuthenticationSession session,
    TimeProvider? clock = null)
{
    private readonly WorkspaceExecutor executor = new(transactions, session, clock ?? TimeProvider.System);

    public ValueTask<FamilyTree> GetAsync(GetFamilyTree request, CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Permission.Read, (transaction, token) => ReadAsync(transaction, request, token), cancellationToken);

    internal static async ValueTask<FamilyTree> ReadAsync(IReadOnlyWorkspaceTransaction transaction, GetFamilyTree request,
        CancellationToken token)
    {
        if (request.PersonId == Guid.Empty || request.HouseholdId == Guid.Empty ||
            request is { HouseholdId: null, PersonId: null }) throw LedgerRelations.Invalid();
        var repository = transaction.Genealogy;
        var homeId = request.HouseholdId;
        if (homeId is null && request.PersonId is { } person)
            homeId = await repository.HouseholdForAsync(person, token).ConfigureAwait(false);
        Household? home = null;
        if (homeId is { } id)
        {
            home = await transaction.Households.FindAsync(id, token).ConfigureAwait(false);
            if (home is not { IsDeleted: false }) throw LedgerRelations.Invalid();
        }

        var anchor = home?.RepresentativePersonId ?? (home is null ? request.PersonId : null);
        var members = (await repository.MembersAsync(homeId, anchor.HasValue ? [anchor.Value] : [], token).ConfigureAwait(false))
            .Select(m => m.Id == home?.RepresentativePersonId ? m with { IsRepresentative = true } : m).ToList();
        var ids = members.Select(m => m.Id).ToHashSet();
        var links = new Dictionary<Guid, KinshipLinkDetails>();
        var pending = ids.ToArray();
        while (pending.Length > 0)
        {
            var found = await repository.LinksAsync(pending, token).ConfigureAwait(false);
            foreach (var row in found)
                if (request.IncludeRelatives || ids.Contains(row.FirstPersonId) && ids.Contains(row.SecondPersonId))
                    links.TryAdd(row.Id, GenealogyMappingProfileMaps.MapToKinshipLinkDetails(row));
            if (!request.IncludeRelatives) break;
            pending = found.SelectMany(l => new[] { l.FirstPersonId, l.SecondPersonId }).Where(ids.Add).ToArray();
        }

        if (ids.Count > members.Count)
        {
            var external = ids.Except(members.Select(m => m.Id)).ToArray();
            var relatives = await repository.MembersAsync(null, external, token).ConfigureAwait(false);
            members.AddRange(relatives.Select(m => m with { IsExternal = true }));
        }
        if (members.Count != ids.Count || request.PersonId is { } focus && !ids.Contains(focus))
            throw LedgerRelations.Invalid();
        var labels = new Dictionary<Guid, string>();
        foreach (var link in links.Values.Where(l => !string.IsNullOrWhiteSpace(l.Input.RelationLabelRaw))
                     .OrderByDescending(l => l.Input.FirstPersonId == anchor || l.Input.SecondPersonId == anchor).ThenBy(l => l.Id))
            if (link.Input.LabelTarget(home?.RepresentativePersonId) is { } target)
                labels.TryAdd(target, link.Input.RelationLabelRaw!);
        for (var i = 0; i < members.Count; i++)
            if (labels.TryGetValue(members[i].Id, out var label))
                members[i] = members[i] with { RelationLabelRaw = label };
        return new(homeId, home?.DisplayNameRaw ?? members[0].NameRaw, home?.HouseholdCode,
            transaction.ContentChangeSequence, members, links.Values.ToArray());
    }

    public ValueTask<long> SaveAsync(SaveKinship request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        InputValidation.Text(request.Reason, "変更理由", 2048, true);
        if (request.Changes is not { Count: > 0 }) throw LedgerRelations.Invalid();
        LedgerValidation.Relations(request.Changes, change => change.Id);
        var permission = Permission.EditLedger;
        foreach (var change in request.Changes)
        {
            if (change.Input is null || change.Id == Guid.Empty || change.ExpectedRevision < 0 ||
                change.Deleted && change.ExpectedRevision == 0) throw LedgerRelations.Invalid();
            if (change.Deleted) permission = Permission.DeleteOrRestore;
            ValidationGuard.EnsureValid(KinshipLinkInputValidator.ValidateFirst(change.Input));
        }
        if (request.Relative is { } relative)
        {
            if (relative.Id == Guid.Empty || relative.HouseholdId == Guid.Empty || !request.Changes.Any(c =>
                !c.Deleted && (c.Input.FirstPersonId == relative.Id || c.Input.SecondPersonId == relative.Id)))
                throw LedgerRelations.Invalid();
            InputValidation.Text(relative.Relationship, "続柄", 512);
            PersonService.ValidateInput(new(relative.Name, relative.Reading));
            if (relative.DeathDate is not null) DeceasedService.ValidateInput(Transcription(relative));
            else if (LivingName(relative) is { } change) DharmaNames.Validate(change);
        }
        return executor.ExecuteAsync(request.OperationId, "Kinship.Save.v1", permission, request, SaveCoreAsync, cancellationToken);
    }

    private async ValueTask<long> SaveCoreAsync(WorkspaceOperation operation, SaveKinship request, CancellationToken token)
    {
        var transaction = operation.Transaction;
        if (request.ExpectedContentSequence != transaction.ContentChangeSequence) throw LedgerValidation.Conflict();
        var repository = transaction.Genealogy;
        var graph = (await repository.ConnectionsAsync(token).ConfigureAwait(false)).ToDictionary(l => l.Id);
        if (request.Relative is { } person) await AddRelativeAsync(operation, person, request, token).ConfigureAwait(false);
        foreach (var id in request.Changes.Where(c => !c.Deleted)
                     .SelectMany(c => new[] { c.Input.FirstPersonId, c.Input.SecondPersonId }).Distinct())
        {
            if (await transaction.People.FindPersonAsync(id, token).ConfigureAwait(false) is not { IsDeleted: false })
                throw LedgerRelations.Invalid();
        }
        foreach (var change in request.Changes)
        {
            var input = change.Input;
            if (input.Kind == KinshipKind.Spouse && input.FirstPersonId.CompareTo(input.SecondPersonId) > 0)
                input = input with { FirstPersonId = input.SecondPersonId, SecondPersonId = input.FirstPersonId };
            var row = await repository.FindAsync(change.Id, token).ConfigureAwait(false);
            if (row is null ? change.ExpectedRevision != 0 : row.Revision != change.ExpectedRevision)
                throw LedgerValidation.Conflict();
            var before = row is null ? null : GenealogyMappingProfileMaps.MapToKinshipLinkDetails(row);
            if (row is null)
            {
                row = new KinshipLink { Id = change.Id, FirstPersonId = input.FirstPersonId, SecondPersonId = input.SecondPersonId, Kind = input.Kind };
                repository.Add(row);
            }
            else
            {
                if (row.FirstPersonId != input.FirstPersonId || row.SecondPersonId != input.SecondPersonId || row.Kind != input.Kind)
                    throw LedgerRelations.Invalid();
                if (row.IsDeleted) session.Capture(Permission.DeleteOrRestore);
                if (change.Deleted && (row.IsDeleted || before!.Input != input)) throw LedgerValidation.Conflict();
            }
            row.LineageKind = input.LineageKind;
            row.SortOrder = input.SortOrder;
            row.RelationLabelRaw = input.RelationLabelRaw;
            row.NoteRaw = input.NoteRaw;
            row.IsDeleted = change.Deleted;
            row.DeletedAtUtc = change.Deleted ? operation.Time : null;
            row.DeletedByUserId = change.Deleted ? operation.ActorId : null;
            row.DeleteReason = change.Deleted ? request.Reason : null;
            var after = GenealogyMappingProfileMaps.MapToKinshipLinkDetails(row);
            if (before == after) throw LedgerValidation.Conflict();
            if (change.Deleted) graph.Remove(row.Id);
            else graph[row.Id] = after.ToConnection();
            var action = before is null ? "Create" : change.Deleted ? "Delete" : before.IsDeleted ? "Restore" : "Update";
            operation.Audit(nameof(KinshipLink), row.Id, action, request.Reason, new { before, after });
        }
        if (FamilyTreeGraph.Validate(graph.Values.ToArray()) is { } issue) throw new UseCaseException(issue.Code, issue.Message);
        return operation.ResultContentSequence;
    }

    private static DeceasedInput Transcription(NewRelative person) => new(person.Id, person.Name, person.DeathDate!,
        person.Reading, DharmaNameRaw: person.DharmaName, DharmaReadingRaw: person.DharmaReading);

    private static LivingNameChange? LivingName(NewRelative person) =>
        string.IsNullOrEmpty(person.DharmaName) && string.IsNullOrEmpty(person.DharmaReading)
            ? null : new(null, new(person.DharmaName ?? "", person.DharmaReading));

    private async ValueTask AddRelativeAsync(WorkspaceOperation operation, NewRelative person, SaveKinship request, CancellationToken token)
    {
        HouseholdRelationInput membership = new(Guid.NewGuid(), person.HouseholdId, person.Relationship);
        if (person.DeathDate is not null)
        {
            var record = new SaveDeceased(request.OperationId, Guid.NewGuid(), 0, Transcription(person), request.Reason)
                { Households = [membership] };
            await new DeceasedService(transactions, session, clock)
                .RegisterCoreAsync(operation, new(record, 0, []), token).ConfigureAwait(false);
        }
        else
        {
            var record = new SavePerson(request.OperationId, person.Id, 0, new(person.Name, person.Reading), request.Reason)
                { Households = [membership], LivingName = LivingName(person) };
            await new PersonService(transactions, session, clock).SaveCoreAsync(operation, record, token).ConfigureAwait(false);
        }
    }
}
