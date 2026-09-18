namespace Danka.NET.Domain.Records;

public sealed class BasicLookup : Entity
{
    public LookupKind Kind { get; set; }
    public string Code { get; set; } = "";
    public string LabelRaw { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}
