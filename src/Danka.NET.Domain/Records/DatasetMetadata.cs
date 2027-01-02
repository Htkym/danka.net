namespace Danka.NET.Domain.Records;

public sealed class DatasetMetadata
{
    public const int CurrentSchemaVersion = 5;
    public int Singleton { get; set; } = 1;
    public Guid DatasetId { get; set; }
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string TempleNameRaw { get; set; } = "";
    public bool IsDemo { get; set; }
    public long ContentChangeSequence { get; set; }
    public int SearchNormalizationVersion { get; set; } = Text.SearchText.Version;
}
