using System.Security.Cryptography;

namespace Danka.NET.Infrastructure.Protection;

/// <summary>Owns the independent symmetric keys for one dataset.</summary>
public sealed class DatasetKeys : IDisposable
{
    private readonly byte[] _databaseKey;
    private readonly byte[] _assetKey;
    private readonly byte[] _backupKey;
    private int _disposed;

    private DatasetKeys(Guid datasetId, Guid keyId, byte[] databaseKey, byte[] assetKey, byte[] backupKey)
    {
        DatasetId = datasetId;
        KeyId = keyId;
        _databaseKey = databaseKey;
        _assetKey = assetKey;
        _backupKey = backupKey;
    }

    public Guid DatasetId { get; }
    public Guid KeyId { get; }
    public ReadOnlySpan<byte> DatabaseKey { get { ThrowIfDisposed(); return _databaseKey; } }
    public ReadOnlySpan<byte> AssetKey { get { ThrowIfDisposed(); return _assetKey; } }
    public ReadOnlySpan<byte> BackupKey { get { ThrowIfDisposed(); return _backupKey; } }

    public static DatasetKeys Create(Guid datasetId)
    {
        if (datasetId == Guid.Empty) throw new ArgumentException("A dataset identifier is required.", nameof(datasetId));
        return new DatasetKeys(datasetId, Guid.NewGuid(), RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        CryptographicOperations.ZeroMemory(_databaseKey);
        CryptographicOperations.ZeroMemory(_assetKey);
        CryptographicOperations.ZeroMemory(_backupKey);
    }

    public override string ToString() => nameof(DatasetKeys);

    internal byte[] Serialize()
    {
        ThrowIfDisposed();
        var value = GC.AllocateUninitializedArray<byte>(96);
        _databaseKey.CopyTo(value, 0);
        _assetKey.CopyTo(value, 32);
        _backupKey.CopyTo(value, 64);
        return value;
    }

    internal static DatasetKeys FromSerialized(Guid datasetId, Guid keyId, ReadOnlySpan<byte> value)
    {
        if (datasetId == Guid.Empty || keyId == Guid.Empty || value.Length != 96)
            throw new InvalidDataException("Invalid dataset key material.");
        return new DatasetKeys(datasetId, keyId, value.Slice(0, 32).ToArray(), value.Slice(32, 32).ToArray(), value.Slice(64, 32).ToArray());
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(nameof(DatasetKeys));
    }
}
