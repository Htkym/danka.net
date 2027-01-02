namespace Danka.NET.Domain.Records;

public sealed class TableExportTemplate : SoftDeletableEntity
{
    public string NameRaw { get; set; } = "";
    public string? DescriptionRaw { get; set; }
    public string? BuiltInKey { get; set; }
    public int SortOrder { get; set; }
    public string DefinitionJson { get; set; } = "";
}
