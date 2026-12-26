using Danka.NET.Infrastructure.Protection;
using System.Security.Cryptography;
using Danka.NET.Infrastructure.Security;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Owns the selected workspace lock and keys. Dispose after all database/file operations have ended.</summary>
public sealed class WorkspaceHandle : IDisposable
{
    private readonly FileStream ownership;
    private bool disposed;
    private readonly WrappedKeyRing ring;
    private readonly TimeProvider clock;
    private DatasetKeys? keys;
    private EncryptedDatasetDatabase? database;
    private SqliteAuthenticationGateway? authentication;
    internal DatasetKeys Keys => keys ?? throw new ObjectDisposedException(nameof(DatasetKeys));
    public string DirectoryPath { get; }
    public string GenerationDirectory { get; }
    public Guid DatasetId => ring.DatasetId;
    public Guid InstallationId { get; }
    public Guid GenerationId { get; }
    internal bool OpenedDemo { get; init; }
    public EncryptedDatasetDatabase Database => database ?? throw new ObjectDisposedException(nameof(EncryptedDatasetDatabase));

    internal SqliteAuthenticationGateway Gateway(PasswordCredentials passwords, TimeProvider provider)
    {
        lock (ownership) return authentication ??= new(Database, passwords, provider);
    }

    internal WorkspaceHandle(string directory, string generationDirectory, WorkspacePointer pointer, DatasetKeys keys, WrappedKeyRing ring, FileStream ownership, TimeProvider clock)
    {
        DirectoryPath = directory; GenerationDirectory = generationDirectory; this.ring = ring; this.clock = clock; this.ownership = ownership;
        InstallationId = pointer.InstallationId; GenerationId = pointer.GenerationId;
        Unlock(keys);
    }

    internal void Unlock(DatasetKeys? opened = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (keys is not null) return;
        keys = opened ?? KeyProtection.UnlockLocal(ring);
        database = new(Path.Combine(GenerationDirectory, "dataset.db"), keys, clock);
    }

    internal bool VerifyRecoveryCode(string recoveryCode)
    {
        try
        {
            using var recovered = KeyProtection.UnlockRecovery(ring, recoveryCode);
            return CryptographicOperations.FixedTimeEquals(recovered.DatabaseKey, Keys.DatabaseKey)
                & CryptographicOperations.FixedTimeEquals(recovered.AssetKey, Keys.AssetKey)
                & CryptographicOperations.FixedTimeEquals(recovered.BackupKey, Keys.BackupKey);
        }
        catch (Exception error) when (error is ArgumentException or CryptographicException or InvalidDataException) { return false; }
    }

    internal void Clear()
    {
        database?.SetSession(null);
        authentication?.Dispose();
        authentication = null;
        database = null;
        keys?.Dispose();
        keys = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Clear(); ownership.Dispose();
    }

    public override string ToString() => nameof(WorkspaceHandle);
}
