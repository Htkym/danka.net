namespace Danka.NET.Application.Storage;

public sealed record StoredAsset(Guid AssetId, Guid KeyId, string CryptoProfileId, long PlaintextLength, long StoredLength,
    string PlaintextSha256, string CiphertextSha256);
