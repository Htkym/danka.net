namespace Danka.NET.Domain.Records;

public enum KinshipKind { ParentChild, Spouse }
public enum LineageKind { Standard, Adopted, FormerSpouse }

public sealed class KinshipLink : SoftDeletableEntity
{
    public Guid FirstPersonId { get; set; }
    public Guid SecondPersonId { get; set; }
    public KinshipKind Kind { get; set; }
    public LineageKind LineageKind { get; set; }
    public string? RelationLabelRaw { get; set; }
    public int SortOrder { get; set; }
    public string? NoteRaw { get; set; }
}
