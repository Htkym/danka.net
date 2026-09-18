namespace Danka.NET.Domain.Records;

public sealed class AssetDescriptor : Entity
{
    public string StorageObjectId { get; set; } = "";
    public AssetKind Kind { get; set; }
    public Guid? DerivativeOfAssetId { get; set; }
    public string? OriginalFileNameRaw { get; set; }
    public string MediaType { get; set; } = "";
    public string PlaintextSha256 { get; set; } = "";
    public string CiphertextSha256 { get; set; } = "";
    public long PlaintextLength { get; set; }
    public long StoredLength { get; set; }
    public int? WidthPx { get; set; }
    public int? HeightPx { get; set; }
    public string CryptoProfileId { get; set; } = "";
    public Guid KeyId { get; set; }
    public MetadataPolicy MetadataPolicy { get; set; }
}
