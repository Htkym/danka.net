using System.Security.Cryptography;
using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

public sealed partial class WorkspaceBootstrap
{
    /// <summary>Explicit administrator-approved upgrade. The previous generation remains available for recovery.</summary>
    public async ValueTask<WorkspaceHandle> UpgradeAsync(string directory, string administratorLogin, string administratorPassword, CancellationToken cancellationToken = default)
    {
        var root = ValidateDirectory(directory);
        FileStream? ownership = AcquireLock(root);
        DatasetKeys? keys = null;
        string? ownedGeneration = null, ownedPending = null;
        var published = false;
        try
        {
            var (pointer, manifest, ring, generation) = await ReadGenerationAsync(root, cancellationToken).ConfigureAwait(false);
            if (manifest.SchemaVersion == DatasetMetadata.CurrentSchemaVersion) throw Error("WORKSPACE_UPGRADE_NOT_REQUIRED", "この保存先は現在の形式です。通常の「開く」を使ってください。");
            keys = KeyProtection.UnlockLocal(ring);
            var original = new EncryptedDatasetDatabase(Path.Combine(generation, "dataset.db"), keys, clock, manifest.SchemaVersion);
            await ValidateDatabaseAsync(original, keys.KeyId, cancellationToken).ConfigureAwait(false);
            // Use the real gateway against the old dataset so failed attempts cannot bypass lockout by discarding a copy.
            using var gateway = new SqliteAuthenticationGateway(original, passwords, clock);
            var actor = await gateway.AuthenticateAsync(administratorLogin, administratorPassword, cancellationToken).ConfigureAwait(false);
            if (actor is not { Role: UserRole.Administrator, Status: UserStatus.Active })
                throw Error("UPGRADE_AUTH_FAILED", "形式更新には管理者の利用者名とパスワードが必要です。");
            cancellationToken.ThrowIfCancellationRequested();
            var id = Guid.NewGuid();
            var generations = Path.Combine(root, "generations");
            var staging = Path.Combine(generations, ".upgrading-" + id.ToString("N"));
            if (Directory.Exists(staging) || File.Exists(staging)) throw InvalidWorkspace();
            Directory.CreateDirectory(staging); ownedGeneration = staging;
            var assetDirectory = Path.Combine(staging, "assets"); Directory.CreateDirectory(assetDirectory);
            var path = Path.Combine(staging, "dataset.db");
            await using (var source = original.OpenContext())
            using (var target = EncryptedSqlite.Open(path, keys.DatabaseKey, create: true))
                ((Microsoft.Data.Sqlite.SqliteConnection)source.Database.GetDbConnection()).BackupDatabase(target);
            await CopyAssetsAsync(Path.Combine(generation, "assets"), assetDirectory, cancellationToken).ConfigureAwait(false);
            await WriteNewJsonAsync(Path.Combine(staging, "keyring.json"), ring, cancellationToken).ConfigureAwait(false);
            using (var connection = EncryptedSqlite.Open(path, keys.DatabaseKey))
                DatasetSchemaUpgrade.Apply(connection, manifest.SchemaVersion, SqliteAuthenticationGateway.NormalizeLogin(administratorLogin), clock, cancellationToken);
            var upgraded = new EncryptedDatasetDatabase(path, keys, clock);
            await using (var db = upgraded.OpenContext())
            {
                var metadata = await db.Set<DatasetMetadata>().SingleAsync(cancellationToken).ConfigureAwait(false);
                metadata.ContentChangeSequence = checked(metadata.ContentChangeSequence + 1);
                db.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(), OperationId = Guid.NewGuid(), ActorKind = ActorKind.User, ActorUserId = actor.UserId,
                    OccurredAtUtc = clock.GetUtcNow(), EntityType = nameof(DatasetMetadata), EntityId = keys.DatasetId, Action = "UpgradeSchema",
                    BeforeAfterJson = JsonSerializer.Serialize(new { formatVersion = 1, before = manifest.SchemaVersion, after = DatasetMetadata.CurrentSchemaVersion, previousGenerationId = pointer.GenerationId })
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                var assets = await db.Set<AssetDescriptor>().AsNoTracking().ToArrayAsync(cancellationToken).ConfigureAwait(false);
                var store = new EncryptedAssetStore(assetDirectory, keys);
                foreach (var asset in assets)
                {
                    if (asset.StorageObjectId != asset.Id.ToString("N") + ".dasset") throw InvalidWorkspace();
                    var plaintext = await store.ReadAsync(new StoredAsset(asset.Id, asset.KeyId, asset.CryptoProfileId, asset.PlaintextLength, asset.StoredLength, asset.PlaintextSha256, asset.CiphertextSha256), cancellationToken).ConfigureAwait(false);
                    CryptographicOperations.ZeroMemory(plaintext);
                }
            }
            await ValidateDatabaseAsync(upgraded, keys.KeyId, cancellationToken).ConfigureAwait(false);
            await WriteNewJsonAsync(Path.Combine(staging, "generation.json"), manifest with { GenerationId = id, SchemaVersion = DatasetMetadata.CurrentSchemaVersion }, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var final = Path.Combine(generations, id.ToString("N"));
            Directory.Move(staging, final); ownedGeneration = final;
            var pending = Path.Combine(root, "workspace.pending-" + id.ToString("N") + ".json");
            var replacement = pointer with { GenerationId = id };
            await using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                ownedPending = pending;
                await JsonSerializer.SerializeAsync(stream, replacement, ManifestJson, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false); stream.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Replace(pending, Path.Combine(root, "workspace.json"), Path.Combine(root, "workspace.previous-" + id.ToString("N") + ".json"));
            published = true;
            var handle = new WorkspaceHandle(root, final, replacement, keys, ring, ownership, clock);
            keys = null; ownership = null;
            return handle;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or Microsoft.Data.Sqlite.SqliteException or CryptographicException)
        {
            throw Error("WORKSPACE_UPGRADE_FAILED", "保存形式を更新できませんでした。以前の世代を保持しています。保存先と空き容量を確認してください。");
        }
        finally
        {
            keys?.Dispose(); ownership?.Dispose();
            if (!published)
            {
                if (ownedPending is not null) TryDeleteFile(ownedPending);
                if (ownedGeneration is not null) TryDeleteGeneration(ownedGeneration, Path.Combine(root, "generations"));
            }
        }
    }

    private static async Task CopyAssetsAsync(string source, string destination, CancellationToken token)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(source))
        {
            token.ThrowIfCancellationRequested(); CheckNotLink(path);
            if (Directory.Exists(path)) throw InvalidWorkspace();
            var name = Path.GetFileName(path);
            if (!name.EndsWith(".dasset", StringComparison.Ordinal)) throw InvalidWorkspace();
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
            var target = Path.Combine(destination, name);
            await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await input.CopyToAsync(output, token).ConfigureAwait(false); await output.FlushAsync(token).ConfigureAwait(false); output.Flush(flushToDisk: true);
            }
            input.Position = 0;
            var sourceHash = await SHA256.HashDataAsync(input, token).ConfigureAwait(false);
            await using var copied = File.OpenRead(target);
            var copiedHash = await SHA256.HashDataAsync(copied, token).ConfigureAwait(false);
            if (!sourceHash.AsSpan().SequenceEqual(copiedHash)) throw InvalidWorkspace();
        }
    }

    private static void TryDeleteFile(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    private static void TryDeleteGeneration(string path, string generations)
    {
        // This invocation created this generation. Never recursively delete outside its verified parent.
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(generations), StringComparison.OrdinalIgnoreCase)) return;
        try { CheckNotLink(path); Directory.Delete(path, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or UseCaseException) { }
    }
}
