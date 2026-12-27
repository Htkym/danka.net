namespace Danka.NET.Domain.Records;

public sealed class PersonSearchAlias : SoftDeletableEntity
{
    public Guid PersonId { get; set; }
    public AliasKind Kind { get; set; }
    public string IdentityKey { get; set; } = "";
    public string TextRaw { get; set; } = "";
    public string? ReadingRaw { get; set; }
    public string SearchKey { get; set; } = "";
}
