namespace Danka.NET.Domain.Records;

public sealed class DeceasedPersonLink : SoftDeletableEntity
{
    public Guid DeceasedRecordId { get; set; }
    public Guid RelatedPersonId { get; set; }
    public string? RelationshipRaw { get; set; }
    public string? RoleLabelRaw { get; set; }
    public string? NoteRaw { get; set; }
}
