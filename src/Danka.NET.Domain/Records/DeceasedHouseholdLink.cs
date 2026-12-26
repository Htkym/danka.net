namespace Danka.NET.Domain.Records;

public sealed class DeceasedHouseholdLink : SoftDeletableEntity, ICsvImportedRecord
{
    public Guid? ImportBatchId { get; set; }
    public Guid DeceasedRecordId { get; set; }
    public Guid HouseholdId { get; set; }
    public string? RelationshipRaw { get; set; }
    public string? NoteRaw { get; set; }
}
