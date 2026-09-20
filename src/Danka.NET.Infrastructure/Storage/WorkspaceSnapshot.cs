using System.Security.Cryptography;
using System.Text.Json;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>A consistent encrypted database copy. The caller holds the manager's operation lease for its entire lifetime.</summary>
internal sealed class WorkspaceSnapshot : IDisposable
{
    private readonly string ownedDirectory;
    private readonly string generation;
    private readonly DatasetKeys keys;
    internal EncryptedDatasetDatabase Database { get; }
    internal string DatabasePath => Path.Combine(ownedDirectory, "dataset.db");
    internal string AssetDirectory => Path.Combine(generation, "assets");
    internal long ContentSequence { get; }
    internal long AuditSequence { get; }
    internal IReadOnlyList<AssetDescriptor> Assets { get; }
    internal WrappedKeyRing RecoveryRing { get; }

    private WorkspaceSnapshot(string directory, WorkspaceHandle workspace, EncryptedDatasetDatabase database,
        long contentSequence, long auditSequence, AssetDescriptor[] assets, WrappedKeyRing recoveryRing)
    {
        ownedDirectory = directory; generation = workspace.GenerationDirectory; keys = workspace.Keys; Database = database;
        ContentSequence = contentSequence; AuditSequence = auditSequence; Assets = assets; RecoveryRing = recoveryRing;
    }

    internal static async ValueTask<WorkspaceSnapshot> CreateAsync(WorkspaceHandle workspace, TimeProvider clock, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckPath(workspace.GenerationDirectory);
        var directory = Path.Combine(workspace.GenerationDirectory, ".snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "dataset.db");
            // SQLite's backup API copies a committed, consistent snapshot, including committed WAL pages.
            // Asset descriptors become visible only after immutable asset files have been written and verified.
            await using (var db = workspace.Database.OpenContext())
            using (var destination = EncryptedSqlite.Open(path, workspace.Keys.DatabaseKey, create: true))
                ((SqliteConnection)db.Database.GetDbConnection()).BackupDatabase(destination);
            token.ThrowIfCancellationRequested();
            var database = new EncryptedDatasetDatabase(path, workspace.Keys, clock);
            await using var copy = database.OpenContext();
            var metadata = await copy.Set<DatasetMetadata>().AsNoTracking().SingleAsync(token).ConfigureAwait(false);
            var audit = await copy.Set<AuditEvent>().MaxAsync(value => (long?)value.Sequence, token).ConfigureAwait(false) ?? 0;
            var assets = await copy.Set<AssetDescriptor>().AsNoTracking().ToArrayAsync(token).ConfigureAwait(false);
            var ringPath = Path.Combine(workspace.GenerationDirectory, "keyring.json"); CheckPath(ringPath);
            await using var file = new FileStream(ringPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
            if (file.Length is < 2 or > 65536) throw new InvalidDataException("Invalid recovery key ring.");
            var ring = await JsonSerializer.DeserializeAsync<WrappedKeyRing>(file, cancellationToken: token).ConfigureAwait(false);
            if (ring is null || ring.Version != 1 || ring.DatasetId != workspace.DatasetId || ring.KeyId != workspace.Keys.KeyId ||
                ring.RecoveryWrappedPayload is null || ring.RecoveryWrappedPayload.Length != AuthenticatedEnvelope.EnvelopeLengthForPlaintext(96))
                throw new InvalidDataException("Invalid recovery key ring.");
            var recovery = ring with { LocalProtectedPayload = [] };
            CryptographicOperations.ZeroMemory(ring.LocalProtectedPayload);
            return new(directory, workspace, database, metadata.ContentChangeSequence, audit, assets, recovery);
        }
        catch { DeleteOwned(directory, workspace.GenerationDirectory); throw; }
    }

    internal async ValueTask VerifyAssetsAsync(CancellationToken token)
    {
        var store = new EncryptedAssetStore(AssetDirectory, keys);
        foreach (var asset in Assets)
        {
            if (asset.StorageObjectId != asset.Id.ToString("N") + ".dasset") throw new InvalidDataException("Invalid asset storage reference.");
            var bytes = await store.ReadAsync(new StoredAsset(asset.Id, asset.KeyId, asset.CryptoProfileId, asset.PlaintextLength,
                asset.StoredLength, asset.PlaintextSha256, asset.CiphertextSha256), token).ConfigureAwait(false);
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static void CheckPath(string path)
    {
        for (var current = new DirectoryInfo(Directory.Exists(path) ? path : Path.GetDirectoryName(path)!); current is not null; current = current.Parent)
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked snapshot path.");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked snapshot path.");
    }

    private static void DeleteOwned(string directory, string generation)
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(directory)), Path.GetFullPath(generation), StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(directory).StartsWith(".snapshot-", StringComparison.Ordinal)) throw new InvalidOperationException("Unexpected snapshot path.");
        CheckPath(directory);
        Directory.Delete(directory, recursive: true);
    }

    public void Dispose() { if (Directory.Exists(ownedDirectory)) DeleteOwned(ownedDirectory, generation); }
}
