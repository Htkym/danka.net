namespace Danka.NET.Domain.Records;

public sealed class PersonHouseholdLink : SoftDeletableEntity, ICsvImportedRecord
{
    public Guid? ImportBatchId { get; set; }
    public Guid PersonId { get; set; }
    public Guid HouseholdId { get; set; }
    public string? RelationshipRaw { get; set; }
    public string? NoteRaw { get; set; }
}
