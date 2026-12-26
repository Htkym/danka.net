using System.Security.Cryptography;
using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

public sealed partial class WorkspaceBootstrap
{
    public ValueTask<CreatedWorkspace> RestoreAsync(string directory, WorkspaceRestoreSetup setup, CancellationToken cancellationToken = default,
        Func<string, CancellationToken, ValueTask<bool>>? confirmRecoveryCode = null) =>
        RestoreCoreAsync(directory, setup, static (_, _, publish) => publish(), cancellationToken, confirmRecoveryCode);

    internal async ValueTask<CreatedWorkspace> RestoreCoreAsync(string directory, WorkspaceRestoreSetup setup,
        Action<WorkspaceHandle, bool, Action> commit, CancellationToken cancellationToken,
        Func<string, CancellationToken, ValueTask<bool>>? confirmRecoveryCode = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ValidateText(setup.Reason, 2048);
        var login = SqliteAuthenticationGateway.NormalizeLogin(setup.AdministratorLogin);
        // Validate and hash before creating a generation; the selected historical user ID is retained below.
        var passwordHash = passwords.Hash(new AppUser(), setup.AdministratorPassword);
        var restoreStartedAt = clock.GetUtcNow();
        var root = ValidateDirectory(directory);
        var generations = Path.Combine(root, "generations");
        FileStream? ownership = AcquireLock(root);
        DatasetKeys? keys = null;
        byte[]? archiveKey = null;
        string? ownedGeneration = null, ownedPending = null;
        var published = false;
        var createdContainer = false;
        string? ownedJournal = null, ownedJournalPending = null;
        try
        {
            await ResolveInterruptedRestoreAsync(root, abandonUnpublished: true, cancellationToken).ConfigureAwait(false);
            await AuthorizeReplacementAsync(root, setup, authenticate: false, cancellationToken).ConfigureAwait(false);
            var archivePath = Path.GetFullPath(setup.ArchivePath);
            for (var entry = new FileInfo(archivePath).Directory; entry is not null; entry = entry.Parent) CheckNotLink(entry.FullName);
            CheckNotLink(archivePath);
            await using var input = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var header = await ProtectedArchive.ReadHeaderAsync(input, cancellationToken).ConfigureAwait(false);
            WrappedKeyRing ring;
            string recoveryCode;
            if (header.Kind == ArchiveKind.Backup)
            {
                ring = new() { DatasetId = header.DatasetId, KeyId = header.KeyId, RecoveryWrappedPayload = header.WrappedKeyMaterial };
                keys = KeyProtection.UnlockRecovery(ring, setup.RecoveryCode);
                archiveKey = keys.BackupKey.ToArray();
                ring = KeyProtection.RewrapLocal(ring, keys);
                recoveryCode = setup.RecoveryCode;
            }
            else
            {
                if (confirmRecoveryCode is null) throw RecoveryCodeRequired();
                archiveKey = KeyProtection.UnwrapPortableKey(header.DatasetId, header.ArchiveId, header.WrappedKeyMaterial, setup.RecoveryCode);
                var created = KeyProtection.Create(header.DatasetId);
                keys = created.Keys; ring = created.KeyRing; recoveryCode = created.RecoveryCode;
            }

            var generationId = Guid.NewGuid();
            var pointer = new WorkspacePointer(1, Guid.NewGuid(), keys.DatasetId, generationId);
            var previous = setup.ReplaceExisting ? (await ReadGenerationAsync(root, cancellationToken).ConfigureAwait(false)).Pointer : null;
            var journal = new RestoreJournal(1, Guid.NewGuid(), pointer, previous);
            ownedJournalPending = Path.Combine(root, "restore-journal.pending-" + journal.OperationId.ToString("N") + ".json");
            await WriteNewJsonAsync(ownedJournalPending, journal, cancellationToken).ConfigureAwait(false);
            var journalPath = Path.Combine(root, RestoreJournalFileName);
            File.Move(ownedJournalPending, journalPath, overwrite: false);
            ownedJournal = journalPath;
            if (!Directory.Exists(generations)) { Directory.CreateDirectory(generations); createdContainer = true; }
            CheckNotLink(generations);
            var staging = Path.Combine(generations, ".restoring-" + generationId.ToString("N"));
            if (Path.Exists(staging)) throw InvalidWorkspace();
            Directory.CreateDirectory(staging); ownedGeneration = staging;
            await WriteNewJsonAsync(Path.Combine(staging, RestoreOwnerFileName), journal, cancellationToken).ConfigureAwait(false);
            Directory.CreateDirectory(Path.Combine(staging, "assets"));
            RestoreCheckpoint?.Invoke("Preparing");
            var manifest = await ReadArchiveGenerationAsync(input, header, archiveKey, staging, keys, cancellationToken).ConfigureAwait(false);
            var databasePath = Path.Combine(staging, "dataset.db");
            var database = new EncryptedDatasetDatabase(databasePath, keys, clock, manifest.DatabaseSchemaVersion);
            await ValidateRestoredGenerationAsync(database, staging, keys, header, manifest, cancellationToken).ConfigureAwait(false);
            if (manifest.DatabaseSchemaVersion != DatasetMetadata.CurrentSchemaVersion)
            {
                using var connection = EncryptedSqlite.Open(databasePath, keys.DatabaseKey);
                DatasetSchemaUpgrade.Apply(connection, manifest.DatabaseSchemaVersion, cancellationToken);
                database = new EncryptedDatasetDatabase(databasePath, keys, clock);
            }
            await ResetRecoveryAdministratorAsync(database, keys.KeyId, login, passwordHash, setup.Reason, header, manifest, restoreStartedAt, cancellationToken).ConfigureAwait(false);
            await ValidateDatabaseAsync(database, keys.KeyId, cancellationToken).ConfigureAwait(false);
            bool demo;
            await using (var db = database.OpenContext())
                demo = await db.Set<DatasetMetadata>().Select(row => row.IsDemo).SingleAsync(cancellationToken).ConfigureAwait(false);
            await WriteNewJsonAsync(Path.Combine(staging, "keyring.json"), ring, cancellationToken).ConfigureAwait(false);
            await WriteNewJsonAsync(Path.Combine(staging, "generation.json"),
                new GenerationManifest(1, keys.DatasetId, keys.KeyId, generationId, DatasetMetadata.CurrentSchemaVersion, EncryptedSqlite.CryptoProfile), cancellationToken).ConfigureAwait(false);
            if (setup.ReplaceExisting)
                await AuthorizeReplacementAsync(root, setup, authenticate: true, cancellationToken).ConfigureAwait(false);
            // A portable import creates a new recovery code. A restart must never publish it before the owner records it.
            var acknowledged = header.Kind == ArchiveKind.PortableExport;
            if (acknowledged && !await confirmRecoveryCode!(recoveryCode, cancellationToken).ConfigureAwait(false)) throw RecoveryCodeRequired();
            cancellationToken.ThrowIfCancellationRequested();
            await WriteNewJsonAsync(Path.Combine(staging, RestoreCompletionFileName), new RestoreCompletion(1, journal.OperationId, generationId,
                await HashFileAsync(Path.Combine(staging, "generation.json"), cancellationToken).ConfigureAwait(false),
                await HashFileAsync(Path.Combine(staging, "keyring.json"), cancellationToken).ConfigureAwait(false)), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var final = Path.Combine(generations, generationId.ToString("N"));
            Directory.Move(staging, final); ownedGeneration = final;
            RestoreCheckpoint?.Invoke("Verified");
            var pending = Path.Combine(root, "workspace.pending-" + generationId.ToString("N") + ".json");
            ownedPending = pending;
            await WriteNewJsonAsync(pending, pointer, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var handle = new WorkspaceHandle(root, final, pointer, keys, ring, ownership, clock);
            var result = new CreatedWorkspace(handle, recoveryCode, acknowledged);
            commit(handle, demo, () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (setup.ReplaceExisting)
                    File.Replace(pending, Path.Combine(root, "workspace.json"), Path.Combine(root, "workspace.previous-" + generationId.ToString("N") + ".json"));
                else File.Move(pending, Path.Combine(root, "workspace.json"), overwrite: false);
                published = true;
                RestoreCheckpoint?.Invoke("Published");
            });
            TryDeleteFile(ownedJournal);
            keys = null; ownership = null;
            return result;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or SqliteException or CryptographicException or ArgumentException or OverflowException)
        {
            throw Error("WORKSPACE_RESTORE_FAILED", "復旧できませんでした。回復情報、書出しファイル、保存先を確認してください。以前のデータは保持しています。");
        }
        finally
        {
            if (archiveKey is not null) CryptographicOperations.ZeroMemory(archiveKey);
            keys?.Dispose();
            if (ownedJournalPending is not null) TryDeleteFile(ownedJournalPending);
            if (!published)
            {
                if (ownedPending is not null) TryDeleteFile(ownedPending);
                if (ownedGeneration is not null) TryDeleteGeneration(ownedGeneration, generations);
                if (ownedJournal is not null && (ownedGeneration is null || !Path.Exists(ownedGeneration)) &&
                    (ownedPending is null || !Path.Exists(ownedPending))) TryDeleteFile(ownedJournal);
                if (createdContainer)
                {
                    try { Directory.Delete(generations, recursive: false); }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            ownership?.Dispose();
        }
    }

    private async Task AuthorizeReplacementAsync(string root, WorkspaceRestoreSetup setup, bool authenticate, CancellationToken token)
    {
        if (!setup.ReplaceExisting)
        {
            if (Directory.EnumerateFileSystemEntries(root).Any(path => Path.GetFileName(path) != "workspace.lock" && !IsUnpublishedJournalFile(path)))
                throw Error("WORKSPACE_NOT_EMPTY", "新しい空のフォルダーを選ぶか、既存データの置換を明示してください。");
            return;
        }
        var (_, manifest, ring, generation) = await ReadGenerationAsync(root, token).ConfigureAwait(false);
        using var keys = KeyProtection.UnlockLocal(ring);
        var database = new EncryptedDatasetDatabase(Path.Combine(generation, "dataset.db"), keys, clock, manifest.SchemaVersion);
        await ValidateDatabaseAsync(database, keys.KeyId, token).ConfigureAwait(false);
        if (!authenticate) return;
        using var gateway = new SqliteAuthenticationGateway(database, passwords, clock);
        var actor = await gateway.AuthenticateAsync(setup.ExistingAdministratorLogin ?? "", setup.ExistingAdministratorPassword ?? "", token).ConfigureAwait(false);
        if (actor is not { Role: UserRole.Administrator, Status: UserStatus.Active })
            throw Error("RESTORE_AUTH_FAILED", "既存データの置換には、現在の管理者の利用者名とパスワードが必要です。");
    }

    private async Task ResetRecoveryAdministratorAsync(EncryptedDatasetDatabase database, Guid keyId, string login, string hash,
        string reason, ArchiveHeader header, ArchiveDatasetManifest manifest, DateTimeOffset startedAt, CancellationToken token)
    {
        await using var db = database.OpenContext();
        await using var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
        var administrator = await db.Set<AppUser>().SingleOrDefaultAsync(user => user.NormalizedLoginName == login && user.Role == UserRole.Administrator, token).ConfigureAwait(false)
            ?? throw Error("RESTORE_ADMIN_REQUIRED", "復旧データに登録されている管理者の利用者名を指定してください。");
        administrator.Status = UserStatus.Active; administrator.CredentialHash = hash; administrator.CredentialProfileVersion = 1;
        administrator.CredentialUpdatedAtUtc = clock.GetUtcNow(); administrator.FailedAttemptCount = 0; administrator.LockoutUntilUtc = null;
        administrator.SecurityVersion = checked(administrator.SecurityVersion + 1);
        var protection = await db.Set<ProtectionSettings>().SingleAsync(token).ConfigureAwait(false);
        protection.RecoveryKeyId = keyId; protection.BackupTarget = null; protection.LastRecoveryVerifiedAtUtc = clock.GetUtcNow();
        foreach (var run in await db.Set<MaintenanceRun>().Where(row => row.Status == MaintenanceStatus.Running).ToArrayAsync(token).ConfigureAwait(false))
        { run.Status = MaintenanceStatus.Interrupted; run.FinishedAtUtc = clock.GetUtcNow(); run.ErrorCode = "RECOVERY_INTERRUPTED"; }
        var metadata = await db.Set<DatasetMetadata>().SingleAsync(token).ConfigureAwait(false);
        metadata.ContentChangeSequence = checked(metadata.ContentChangeSequence + 1);
        var recoveryRun = new MaintenanceRun
        {
            Id = Guid.NewGuid(), Kind = header.Kind == ArchiveKind.Backup ? MaintenanceKind.Restore : MaintenanceKind.PortableImport,
            TriggerKind = MaintenanceTrigger.Manual, StartedAtUtc = startedAt, FinishedAtUtc = clock.GetUtcNow(),
            SnapshotSequence = manifest.SnapshotContentSequence, Status = MaintenanceStatus.Succeeded
        };
        db.Add(recoveryRun);
        db.Add(new AuditEvent
        {
            Id = Guid.NewGuid(), OperationId = recoveryRun.Id, ActorKind = ActorKind.Recovery, OccurredAtUtc = clock.GetUtcNow(),
            EntityType = nameof(DatasetMetadata), EntityId = header.DatasetId, Action = header.Kind == ArchiveKind.Backup ? "RestoreBackup" : "ImportPortable",
            Reason = reason, BeforeAfterJson = JsonSerializer.Serialize(new { formatVersion = 1, manifest.DatabaseSchemaVersion, header.ArchiveId, manifest.SnapshotContentSequence, maintenanceRunId = recoveryRun.Id, administratorId = administrator.Id, authenticationReset = true })
        });
        await db.SaveChangesAsync(token).ConfigureAwait(false);
        await transaction.CommitAsync(token).ConfigureAwait(false);
    }
}
