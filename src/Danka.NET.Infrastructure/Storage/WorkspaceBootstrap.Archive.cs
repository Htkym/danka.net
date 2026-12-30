using System.Security.Cryptography;
using System.Text.Json;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

public sealed partial class WorkspaceBootstrap
{
    private async Task<ArchiveDatasetManifest> ReadArchiveGenerationAsync(Stream input, ArchiveHeader header, byte[] archiveKey,
        string staging, DatasetKeys keys, CancellationToken token)
    {
        var portable = header.Kind == ArchiveKind.PortableExport;
        var databasePath = Path.Combine(staging, "dataset.db");
        using var connection = portable ? EncryptedSqlite.Open(databasePath, keys.DatabaseKey, create: true) : null;
        SqliteTransaction? transaction = null;
        try
        {
            ArchiveDatasetManifest? manifest = null;
            var remaining = new HashSet<string>(StringComparer.Ordinal);
            var assets = new Dictionary<Guid, StoredAsset>();
            await ProtectedArchive.ReadAsync(input, header, archiveKey, async (name, content, cancellation) =>
            {
                if (manifest is null)
                {
                    if (name != "dataset.json") throw new InvalidDataException("Dataset manifest must precede data.");
                    var bytes = await ReadBoundedAsync(content, 32 * 1024 * 1024, cancellation).ConfigureAwait(false);
                    try { manifest = JsonSerializer.Deserialize<ArchiveDatasetManifest>(bytes, ManifestJson) ?? throw new InvalidDataException("Missing dataset manifest."); }
                    finally { CryptographicOperations.ZeroMemory(bytes); }
                    ValidateArchiveManifest(manifest, header);
                    foreach (var file in manifest.Files) remaining.Add(file.Path);
                    if (portable)
                    {
                        await using var db = DankaDbContext.ForVersion(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection!).Options, manifest.DatabaseSchemaVersion, clock);
                        db.CreateSchema();
                        transaction = connection!.BeginTransaction();
                        using var defer = connection.CreateCommand();
                        defer.Transaction = transaction;
                        defer.CommandText = "PRAGMA defer_foreign_keys=ON";
                        defer.ExecuteNonQuery();
                        foreach (var table in PortableTableCodec.TablesFor(manifest.DatabaseSchemaVersion)) remaining.Add("data/" + table.ToLowerInvariant() + ".jsonl");
                        remaining.UnionWith(["csv/households.csv", "csv/deceased-records.csv", "csv/burial-spaces.csv", "schema/portable-v1.json", "readme.txt"]);
                    }
                    return;
                }
                if (!remaining.Remove(name)) throw new InvalidDataException("Unexpected or duplicate dataset entry.");
                if (portable && name.StartsWith("data/", StringComparison.Ordinal))
                {
                    await PortableTableCodec.ImportTableAsync(connection!, name, content, cancellation, manifest.DatabaseSchemaVersion).ConfigureAwait(false);
                    return;
                }
                if (portable && (name.StartsWith("csv/", StringComparison.Ordinal) || name == "readme.txt" || name == "schema/portable-v1.json"))
                {
                    await content.CopyToAsync(Stream.Null, cancellation).ConfigureAwait(false); return;
                }
                var expected = manifest.Files.Single(file => file.Path == name);
                if (portable)
                {
                    var bytes = await ReadBoundedAsync(content, AuthenticatedEnvelope.MaxPlaintextLength, cancellation).ConfigureAwait(false);
                    try
                    {
                        if (bytes.LongLength != expected.Length || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected.Sha256, StringComparison.Ordinal))
                            throw new InvalidDataException("Portable asset differs from dataset manifest.");
                        var stored = await new EncryptedAssetStore(Path.Combine(staging, "assets"), keys).WriteAsync(expected.AssetId!.Value, bytes, cancellation).ConfigureAwait(false);
                        assets.Add(stored.AssetId, stored);
                    }
                    finally { CryptographicOperations.ZeroMemory(bytes); }
                }
                else
                {
                    var path = expected.AssetId is { } id ? Path.Combine(staging, "assets", id.ToString("N") + ".dasset") : databasePath;
                    await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.WriteThrough);
                    await CopyArchiveFileAsync(content, output, expected, cancellation).ConfigureAwait(false);
                    await output.FlushAsync(cancellation).ConfigureAwait(false); output.Flush(flushToDisk: true);
                }
            }, token).ConfigureAwait(false);
            if (manifest is null || remaining.Count != 0) throw new InvalidDataException("Missing dataset entries.");
            if (transaction is not null) await transaction.CommitAsync(token).ConfigureAwait(false);
            if (portable)
            {
                var options = new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection!).Options;
                await using var db = DankaDbContext.ForVersion(options, manifest.DatabaseSchemaVersion, clock);
                var descriptors = await db.Set<AssetDescriptor>().AsNoTracking().ToArrayAsync(token).ConfigureAwait(false);
                if (descriptors.Length != assets.Count) throw new InvalidDataException("Missing asset metadata.");
                using var update = connection!.BeginTransaction();
                foreach (var descriptor in descriptors)
                {
                    if (!assets.TryGetValue(descriptor.Id, out var stored) || descriptor.PlaintextLength != stored.PlaintextLength ||
                        descriptor.PlaintextSha256 != stored.PlaintextSha256 || descriptor.StorageObjectId != descriptor.Id.ToString("N") + ".dasset")
                        throw new InvalidDataException("Portable asset metadata mismatch.");
                    using var command = connection.CreateCommand();
                    command.CommandText = "UPDATE AssetDescriptor SET KeyId=$key, CryptoProfileId=$profile, StoredLength=$length, CiphertextSha256=$hash WHERE Id=$id";
                    command.Parameters.AddWithValue("$key", stored.KeyId); command.Parameters.AddWithValue("$profile", stored.CryptoProfileId);
                    command.Parameters.AddWithValue("$length", stored.StoredLength); command.Parameters.AddWithValue("$hash", stored.CiphertextSha256); command.Parameters.AddWithValue("$id", stored.AssetId);
                    if (await command.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1) throw new InvalidDataException("Missing asset row.");
                }
                await update.CommitAsync(token).ConfigureAwait(false);
            }
            return manifest;
        }
        finally { transaction?.Dispose(); }
    }

    private static void ValidateArchiveManifest(ArchiveDatasetManifest manifest, ArchiveHeader header)
    {
        var tables = PortableTableCodec.TablesFor(manifest.DatabaseSchemaVersion);
        if (manifest.FormatVersion != 1 || manifest.Kind != header.Kind || manifest.ArchiveId != header.ArchiveId || manifest.DatasetId != header.DatasetId ||
            manifest.DatabaseSchemaVersion is < 1 or > DatasetMetadata.CurrentSchemaVersion ||
            manifest.MapSchemaVersion != (manifest.DatabaseSchemaVersion < 3 ? "1" : MapRevision.CurrentSchemaVersion) || manifest.DatabaseProfile != EncryptedSqlite.CryptoProfile ||
            manifest.CompletenessStatus != "Complete" || manifest.CreatedAtUtc.Offset != TimeSpan.Zero || manifest.SnapshotContentSequence < 0 || manifest.SnapshotAuditSequence < 0 ||
            manifest.Entities is null || manifest.Files is null || manifest.RetainedRevisions is null || manifest.TemplateVersions is null || manifest.OmittedSecrets is null ||
            manifest.Entities.Count != tables.Count || manifest.Entities.Select(row => row.Table).Distinct(StringComparer.Ordinal).Count() != tables.Count ||
            manifest.Entities.Any(row => !tables.Contains(row.Table) || row.Rows < 0 || row.DeletedRows < 0 || row.DeletedRows > row.Rows || row.States is null || row.States.Values.Any(count => count < 0)))
            throw new InvalidDataException("Unsupported dataset manifest.");
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var assetIds = new HashSet<Guid>();
        foreach (var file in manifest.Files)
        {
            if (file.Length < 0 || file.Sha256 is null || file.Sha256.Length != 64 || file.Sha256.Any(c => c is not (>= '0' and <= '9' or >= 'A' and <= 'F')) || !paths.Add(file.Path))
                throw new InvalidDataException("Invalid dataset file declaration.");
            if (file.AssetId is { } id)
            {
                var backup = header.Kind == ArchiveKind.Backup;
                var limit = backup ? AuthenticatedEnvelope.EnvelopeLengthForPlaintext(AuthenticatedEnvelope.MaxPlaintextLength) : AuthenticatedEnvelope.MaxPlaintextLength;
                if (id == Guid.Empty || !assetIds.Add(id) || file.Length > limit || file.Purpose != (backup ? "EncryptedAsset" : "Asset") ||
                    file.Path != "assets/" + id.ToString("N") + (backup ? ".dasset" : ".bin")) throw new InvalidDataException("Invalid asset path.");
            }
            else if (header.Kind != ArchiveKind.Backup || file.Path != "database/data.db" || file.Purpose != "Database")
                throw new InvalidDataException("Invalid database path.");
        }
        if ((header.Kind == ArchiveKind.Backup) != paths.Contains("database/data.db")) throw new InvalidDataException("Missing backup database.");
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream input, int limit, CancellationToken token)
    {
        using var output = new MemoryStream();
        var buffer = new byte[65536];
        try
        {
            int read;
            while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                if (output.Length + read > limit) throw new InvalidDataException("Archive entry exceeds its limit.");
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }
        finally { CryptographicOperations.ZeroMemory(buffer); CryptographicOperations.ZeroMemory(output.GetBuffer()); }
    }

    private static async Task CopyArchiveFileAsync(Stream input, Stream output, ArchiveFileReference expected, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536]; long length = 0;
        try
        {
            int read;
            while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                length = checked(length + read);
                if (length > expected.Length) throw new InvalidDataException("Archive file length mismatch.");
                hash.AppendData(buffer.AsSpan(0, read));
                await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            }
            if (length != expected.Length || Convert.ToHexString(hash.GetHashAndReset()) != expected.Sha256) throw new InvalidDataException("Archive file hash mismatch.");
        }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }
}
