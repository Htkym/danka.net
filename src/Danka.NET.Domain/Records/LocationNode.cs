namespace Danka.NET.Domain.Records;

public sealed class LocationNode : Entity
{
    public Guid BurialSiteId { get; set; }
    public Guid? ParentId { get; set; }
    public LocationKind Kind { get; set; }
    public string? CodeRaw { get; set; }
    public string NameRaw { get; set; } = "";
    public int SortOrder { get; set; }
}
