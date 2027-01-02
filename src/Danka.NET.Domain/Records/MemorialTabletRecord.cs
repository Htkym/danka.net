namespace Danka.NET.Domain.Records;

public sealed class MemorialTabletRecord : SoftDeletableEntity
{
    public Guid BurialSpaceId { get; set; }
    public Guid? HouseholdId { get; set; }
    public Guid? DeceasedRecordId { get; set; }
    public string? InscriptionRaw { get; set; }
    public string? NoteRaw { get; set; }
}
