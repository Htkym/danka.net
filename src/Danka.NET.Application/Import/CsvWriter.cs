using Danka.NET.Application.Burial;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;

namespace Danka.NET.Application.Import;

internal sealed class CsvWriter(WorkspaceOperation operation, CsvImportBatch batch)
{
    private IPeopleRepository People => operation.Transaction.People;

    internal void AddHousehold(HouseholdInput input, PersonInput? representative)
    {
        var row = new Household { Id = Guid.NewGuid() };
        var person = representative is null ? null : AddPerson(row.Id, representative, "本人", null, null);
        HouseholdService.Assign(row, input with { RepresentativePersonId = person?.Id });
        Add(row, operation.Transaction.Households.Add);
    }

    internal Person AddPerson(Guid householdId, PersonInput input, string? relationship, string? dharma, string? reading)
    {
        var person = PersonService.Store(operation, Guid.NewGuid(), input);
        Track(person);
        Add(new PersonHouseholdLink
        {
            Id = Guid.NewGuid(), PersonId = person.Id, HouseholdId = householdId, RelationshipRaw = relationship
        }, People.Add);
        if (dharma is not null) AddDharma(person.Id, dharma, reading, DharmaNameKind.Living);
        return person;
    }

    internal void AddDeceased(Guid householdId, DeceasedInput input, string? relationship, bool hasDharma)
    {
        var personId = input.PersonId == Guid.Empty
            ? AddPerson(householdId, new(input.SecularNameRaw, input.SecularReadingRaw), relationship, null, null).Id
            : input.PersonId;
        var row = new DeceasedRecord
        {
            Id = Guid.NewGuid(), PersonId = personId, SecularNameRaw = input.SecularNameRaw, SecularReadingRaw = input.SecularReadingRaw,
            SecularSearchKey = Key(input.SecularNameRaw, input.SecularReadingRaw),
            DeathDate = LedgerValidation.Date(input.DeathDate, null, operation)!,
            RecordedAgeLabel = input.RecordedAgeLabel, RecordedAgeText = input.RecordedAgeText, NoteRaw = input.NoteRaw
        };
        Add(row, People.Add);
        Add(new DeceasedHouseholdLink
        {
            Id = Guid.NewGuid(), HouseholdId = householdId, DeceasedRecordId = row.Id, RelationshipRaw = relationship
        }, People.Add);
        if (!hasDharma && input.DharmaNameRaw is { } dharma) AddDharma(personId, dharma, input.DharmaReadingRaw, DharmaNameKind.Posthumous);
    }

    internal void AddSpace(BurialSpaceInput input, Guid? home)
    {
        var space = new BurialSpace { Id = Guid.NewGuid() };
        Track(space);
        operation.Transaction.Burials.Add(space);
        BurialService.ApplySpace(operation, space, input, null, null);
        if (!home.HasValue) return;
        Add(new BurialRight
        {
            Id = Guid.NewGuid(), HouseholdId = home, BurialSpaceId = space.Id,
            Status = CurrentRecordStatus.Current, EntryKind = EntryKind.Baseline
        }, operation.Transaction.Burials.Add);
    }

    private void AddDharma(Guid personId, string name, string? reading, DharmaNameKind kind) =>
        Add(new DharmaNameRecord
        {
            Id = Guid.NewGuid(), PersonId = personId, NameRaw = name, ReadingRaw = reading, SearchKey = Key(name, reading),
            Status = CurrentRecordStatus.Current, Kind = kind
        }, People.Add);

    private static string Key(string raw, string? reading) => SearchText.Normalize(raw) + "\n" + SearchText.Normalize(reading);

    private void Add<T>(T row, Action<T> add) where T : Entity, ICsvImportedRecord
    {
        Track(row);
        add(row);
        operation.Audit(typeof(T).Name, row.Id, "CsvImport", null, new { row.ImportBatchId });
    }

    private void Track(ICsvImportedRecord row)
    {
        row.ImportBatchId = batch.Id;
        batch.RecordCount++;
    }
}
