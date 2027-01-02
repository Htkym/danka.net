using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Explicit creation/opening. Existing datasets are never initialized or repaired implicitly.</summary>
public sealed partial class WorkspaceBootstrap(PasswordCredentials passwords, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private static readonly JsonSerializerOptions ManifestJson = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public async ValueTask<CreatedWorkspace> CreateAsync(string directory, WorkspaceSetup setup, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(setup);
        ValidateText(setup.TempleNameRaw, 512); ValidateText(setup.AdministratorDisplayName, 512);
        var normalizedLogin = SqliteAuthenticationGateway.NormalizeLogin(setup.AdministratorLogin);
        var administrator = new AppUser
        {
            Id = Guid.NewGuid(), LoginName = setup.AdministratorLogin, NormalizedLoginName = normalizedLogin,
            DisplayNameRaw = setup.AdministratorDisplayName, Role = UserRole.Administrator, Status = UserStatus.Active,
            CredentialUpdatedAtUtc = clock.GetUtcNow()
        };
        administrator.CredentialHash = passwords.Hash(administrator, setup.AdministratorPassword);
        cancellationToken.ThrowIfCancellationRequested();
        var root = ValidateDirectory(directory);
        if (Directory.EnumerateFileSystemEntries(root).Any()) throw Error("WORKSPACE_NOT_EMPTY", "新規作成には空のフォルダーを選んでください。既存データは上書きしません。");
        FileStream? ownership = AcquireLock(root);
        DatasetKeys? keys = null;
        try
        {
            // Repeat under the process lock. Do not erase unrelated files if another process created any.
            if (Directory.EnumerateFileSystemEntries(root).Any(path => Path.GetFileName(path) != "workspace.lock"))
                throw Error("WORKSPACE_NOT_EMPTY", "新規作成には空のフォルダーを選んでください。");
            var created = KeyProtection.Create(Guid.NewGuid());
            keys = created.Keys;
            var generationId = Guid.NewGuid();
            var pointer = new WorkspacePointer(1, Guid.NewGuid(), keys.DatasetId, generationId);
            var generations = Path.Combine(root, "generations");
            Directory.CreateDirectory(generations);
            var staging = Path.Combine(generations, ".creating-" + generationId.ToString("N"));
            var final = Path.Combine(generations, generationId.ToString("N"));
            Directory.CreateDirectory(staging);
            Directory.CreateDirectory(Path.Combine(staging, "assets"));
            var databasePath = Path.Combine(staging, "dataset.db");
            using (var connection = EncryptedSqlite.Open(databasePath, keys.DatabaseKey, create: true))
            await using (var db = new DankaDbContext(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite(connection).Options, clock))
            {
                db.CreateSchema();
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                db.AddRange(administrator,
                    new DatasetMetadata { DatasetId = keys.DatasetId, TempleNameRaw = setup.TempleNameRaw, IsDemo = setup.IsDemo, ContentChangeSequence = 1 },
                    new ProtectionSettings { Id = Guid.NewGuid(), RecoveryKeyId = keys.KeyId },
                    new AuditEvent
                    {
                        Id = Guid.NewGuid(), OperationId = Guid.NewGuid(), ActorKind = ActorKind.User, ActorUserId = administrator.Id,
                        OccurredAtUtc = clock.GetUtcNow(), EntityType = nameof(DatasetMetadata), EntityId = keys.DatasetId, Action = "CreateWorkspace",
                        BeforeAfterJson = JsonSerializer.Serialize(new { formatVersion = 1, setup.IsDemo, administratorId = administrator.Id })
                    });
                db.AddRange(GuideTemplateSettings.CreateDefaults());
                DatasetDefaults.Seed(db, administrator.Id, clock.GetUtcNow());
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            await WriteNewJsonAsync(Path.Combine(staging, "keyring.json"), created.KeyRing, cancellationToken).ConfigureAwait(false);
            await WriteNewJsonAsync(Path.Combine(staging, "generation.json"),
                new GenerationManifest(1, keys.DatasetId, keys.KeyId, generationId, DatasetMetadata.CurrentSchemaVersion, EncryptedSqlite.CryptoProfile), cancellationToken).ConfigureAwait(false);
            await ValidateDatabaseAsync(new(databasePath, keys, clock), keys.KeyId, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(staging, final);
            // Publish only a fully initialized generation. If interrupted earlier, Open refuses the incomplete workspace.
            var pending = Path.Combine(root, "workspace.pending.json");
            await WriteNewJsonAsync(pending, pointer, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(pending, Path.Combine(root, "workspace.json"), overwrite: false);
            var handle = new WorkspaceHandle(root, final, pointer, keys, created.KeyRing, ownership, clock);
            keys = null; ownership = null;
            return new(handle, created.RecoveryCode);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SqliteException or CryptographicException)
        {
            throw Error("WORKSPACE_CREATE_FAILED", "保存先の作成に失敗しました。既存データは上書きしていません。空の別フォルダーを選ぶか、保存先の状態を確認してください。");
        }
        finally { keys?.Dispose(); ownership?.Dispose(); }
    }

    public async ValueTask<WorkspaceHandle> OpenAsync(string directory, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = ValidateDirectory(directory);
        FileStream? ownership = AcquireLock(root);
        DatasetKeys? keys = null;
        try
        {
            await ResolveInterruptedRestoreAsync(root, abandonUnpublished: false, cancellationToken).ConfigureAwait(false);
            var (pointer, manifest, ring, generation) = await ReadGenerationAsync(root, cancellationToken).ConfigureAwait(false);
            keys = KeyProtection.UnlockLocal(ring);
            var database = new EncryptedDatasetDatabase(Path.Combine(generation, "dataset.db"), keys, clock, manifest.SchemaVersion);
            if (manifest.SchemaVersion != DatasetMetadata.CurrentSchemaVersion)
            {
                await ValidateDatabaseAsync(database, keys.KeyId, cancellationToken).ConfigureAwait(false);
                throw Error("WORKSPACE_UPGRADE_REQUIRED", "以前の形式の保存先です。管理者として保存形式を更新してください。元のデータは保持されます。");
            }
            var demo = InspectCurrent(database, keys.KeyId, cancellationToken);
            var handle = new WorkspaceHandle(root, generation, pointer, keys, ring, ownership, clock) { OpenedDemo = demo };
            keys = null; ownership = null;
            return handle;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or SqliteException or CryptographicException or ArgumentException)
        {
            throw InvalidWorkspace();
        }
        finally { keys?.Dispose(); ownership?.Dispose(); }
    }

    private static async ValueTask<(WorkspacePointer Pointer, GenerationManifest Manifest, WrappedKeyRing Ring, string Directory)> ReadGenerationAsync(string root, CancellationToken token)
    {
        var pointer = await ReadJsonAsync<WorkspacePointer>(Path.Combine(root, "workspace.json"), token).ConfigureAwait(false);
        return await ReadGenerationAsync(root, pointer, token).ConfigureAwait(false);
    }

    private static async ValueTask<(WorkspacePointer Pointer, GenerationManifest Manifest, WrappedKeyRing Ring, string Directory)> ReadGenerationAsync(string root, WorkspacePointer pointer, CancellationToken token)
    {
        if (pointer.FormatVersion != 1 || pointer.InstallationId == Guid.Empty || pointer.DatasetId == Guid.Empty || pointer.GenerationId == Guid.Empty) throw InvalidWorkspace();
        var generations = Path.Combine(root, "generations"); CheckNotLink(generations);
        var generation = Path.Combine(generations, pointer.GenerationId.ToString("N"));
        CheckNotLink(generation); CheckNotLink(Path.Combine(generation, "assets")); CheckNotLink(Path.Combine(generation, "dataset.db"));
        var manifest = await ReadJsonAsync<GenerationManifest>(Path.Combine(generation, "generation.json"), token).ConfigureAwait(false);
        if (manifest.FormatVersion != 1 || manifest.SchemaVersion is < 1 or > DatasetMetadata.CurrentSchemaVersion || manifest.DatabaseProfile != EncryptedSqlite.CryptoProfile ||
            manifest.DatasetId != pointer.DatasetId || manifest.GenerationId != pointer.GenerationId || manifest.KeyId == Guid.Empty) throw InvalidWorkspace();
        var ring = await ReadJsonAsync<WrappedKeyRing>(Path.Combine(generation, "keyring.json"), token).ConfigureAwait(false);
        if (ring.DatasetId != pointer.DatasetId || ring.KeyId != manifest.KeyId) throw InvalidWorkspace();
        return (pointer, manifest, ring, generation);
    }

    private static bool InspectCurrent(EncryptedDatasetDatabase database, Guid keyId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var connection = database.OpenVerifiedConnection();
        if (DatasetSchemaValidator.Fingerprint(connection) != DatasetSchemaValidator.CurrentFingerprint)
            throw Error("SCHEMA_UNSUPPORTED", "保存データの構造が対応形式と一致しません。元のデータは変更していません。");
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT IsDemo FROM DatasetMetadata
            WHERE Singleton = 1 AND EXISTS (SELECT 1 FROM AppUser WHERE Role = 'Administrator' AND Status = 'Active')
            AND (SELECT count(*) FROM ProtectionSettings WHERE RecoveryKeyId = $key) = 1
            AND (SELECT count(*) FROM GuideTemplateSettings) = $profiles
            """;
        command.Parameters.AddWithValue("$key", keyId);
        command.Parameters.AddWithValue("$profiles", GuideTemplateSettings.Profiles.Count);
        var demo = command.ExecuteScalar();
        token.ThrowIfCancellationRequested();
        return demo switch { 1L => true, 0L => false, _ => throw InvalidWorkspace() };
    }

    internal static async ValueTask ValidateDatabaseAsync(EncryptedDatasetDatabase database, Guid expectedKeyId, CancellationToken cancellationToken)
    {
        await using var db = database.OpenContext();
        DatasetSchemaValidator.Validate(db, database.SchemaVersion);
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) || reader.GetString(0) != "ok" || await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                throw InvalidWorkspace();
        command.CommandText = "PRAGMA foreign_key_check";
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) throw InvalidWorkspace();
        if (!await db.Set<AppUser>().AnyAsync(user => user.Role == UserRole.Administrator && user.Status == UserStatus.Active, cancellationToken).ConfigureAwait(false) ||
            await db.Set<ProtectionSettings>().CountAsync(value => value.RecoveryKeyId == expectedKeyId, cancellationToken).ConfigureAwait(false) != 1 ||
            await db.Set<GuideTemplateSettings>().CountAsync(cancellationToken).ConfigureAwait(false) != SystemSchema.TemplateProfiles(database.SchemaVersion).Count())
            throw InvalidWorkspace();
    }

    private static string ValidateDirectory(string directory)
    {
        try
        {
            var root = Path.GetFullPath(directory);
            if (!OperatingSystem.IsWindows() || root.StartsWith("\\\\", StringComparison.Ordinal) || !Directory.Exists(root) ||
                new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Network)
                throw Error("WORKSPACE_PATH_INVALID", "このPC内の既存フォルダーを選んでください。");
            for (var current = new DirectoryInfo(root); current is not null; current = current.Parent) CheckNotLink(current.FullName);
            return root;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw Error("WORKSPACE_PATH_INVALID", "このPC内の既存フォルダーを選んでください。");
        }
    }

    private static FileStream AcquireLock(string root)
    {
        var path = Path.Combine(root, "workspace.lock");
        try
        {
            if (File.Exists(path)) CheckNotLink(path);
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException) { throw Error("WORKSPACE_IN_USE", "この保存先は使用中か、開けない状態です。他のDanka.NETを終了して確認してください。"); }
        catch (UnauthorizedAccessException) { throw Error("WORKSPACE_ACCESS_DENIED", "この保存先を開く権限を確認してください。"); }
    }

    private static void CheckNotLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw InvalidWorkspace();
    }

    private static async ValueTask<T> ReadJsonAsync<T>(string path, CancellationToken cancellationToken) where T : class
    {
        CheckNotLink(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        if (stream.Length is < 2 or > 65536) throw InvalidWorkspace();
        return await JsonSerializer.DeserializeAsync<T>(stream, ManifestJson, cancellationToken).ConfigureAwait(false) ?? throw InvalidWorkspace();
    }

    private static async ValueTask WriteNewJsonAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough);
        await JsonSerializer.SerializeAsync(stream, value, ManifestJson, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static void ValidateText(string value, int maximum)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximum) throw Error("VALIDATION_FAILED", "寺院名と管理者の表示名を確認してください。");
        try { _ = new UTF8Encoding(false, true).GetByteCount(value); }
        catch (EncoderFallbackException) { throw Error("VALIDATION_FAILED", "入力に保存できない文字が含まれています。"); }
    }

    private static UseCaseException InvalidWorkspace() => Error("WORKSPACE_INVALID", "保存先の形式・鍵・整合性を確認できません。元のデータは変更していません。");
    private static UseCaseException Error(string code, string message) => new(code, message);
}
