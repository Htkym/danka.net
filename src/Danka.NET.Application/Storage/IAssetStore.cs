namespace Danka.NET.Application.Storage;

/// <summary>Immutable encrypted objects. Business transactions separately own their database references.</summary>
public interface IAssetStore
{
    ValueTask<StoredAsset> WriteAsync(Guid assetId, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default);
    ValueTask<byte[]> ReadAsync(StoredAsset asset, CancellationToken cancellationToken = default);
}
