using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

public sealed partial class WorkspaceBootstrap
{
    private const string RestoreJournalFileName = "restore-journal.json";
    private const string RestoreCompletionFileName = "restore.complete.json";
    private const string RestoreOwnerFileName = "restore.owner.json";

    // Tests stop a separate process at these durable boundaries; normal error cleanup is unchanged.
    internal Action<string>? RestoreCheckpoint { get; init; }

    private static UseCaseException RecoveryCodeRequired() => Error("RESTORE_RECOVERY_CODE_REQUIRED",
        "新しい回復コードの保管を確認できなかったため、復旧を中止しました。もう一度復旧を実行してください。");

    private async Task ResolveInterruptedRestoreAsync(string root, bool abandonUnpublished, CancellationToken token)
    {
        var journalPath = Path.Combine(root, RestoreJournalFileName);
        if (!Path.Exists(journalPath)) return;
        var journal = await ReadJsonAsync<RestoreJournal>(journalPath, token).ConfigureAwait(false);
        if (journal.FormatVersion != 1 || journal.OperationId == Guid.Empty || !ValidPointer(journal.NewPointer) ||
            (journal.PreviousPointer is { } previous && (!ValidPointer(previous) || previous.GenerationId == journal.NewPointer.GenerationId)))
            throw InvalidWorkspace();

        var pointerPath = Path.Combine(root, "workspace.json");
        var current = Path.Exists(pointerPath) ? await ReadJsonAsync<WorkspacePointer>(pointerPath, token).ConfigureAwait(false) : null;
        var generations = Path.Combine(root, "generations");
        if (Path.Exists(generations)) CheckNotLink(generations);
        var id = journal.NewPointer.GenerationId.ToString("N");
        var staging = Path.Combine(generations, ".restoring-" + id);
        var final = Path.Combine(generations, id);
        var pending = Path.Combine(root, "workspace.pending-" + id + ".json");

        if (current == journal.NewPointer)
        {
            await ValidateCompletedRestoreAsync(root, journal, token).ConfigureAwait(false);
            TryDeleteFile(journalPath);
            return;
        }
        if (current is not null && current != journal.PreviousPointer) throw InvalidWorkspace();
        if (journal.PreviousPointer is not null)
        {
            // An uncommitted replacement always resumes the previous generation. Never infer that reauthentication happened.
            var (_, manifest, ring, generation) = await ReadGenerationAsync(root, journal.PreviousPointer, token).ConfigureAwait(false);
            using var keys = KeyProtection.UnlockLocal(ring);
            await ValidateDatabaseAsync(new(Path.Combine(generation, "dataset.db"), keys, clock, manifest.SchemaVersion), keys.KeyId, token).ConfigureAwait(false);
            if (current is null)
                await PublishRecoveredPointerAsync(root, journal.PreviousPointer, token).ConfigureAwait(false);
            if (abandonUnpublished) await AbandonRestoreAsync(root, journal, staging, final, pending, token).ConfigureAwait(false);
            return;
        }

        // A fresh destination has no previous generation. An explicit retry may discard only this journal's owned files.
        if (abandonUnpublished)
        {
            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "workspace.lock", RestoreJournalFileName, "generations", Path.GetFileName(pending) };
            if (Directory.EnumerateFileSystemEntries(root).Any(path => !allowed.Contains(Path.GetFileName(path)) && !IsUnpublishedJournalFile(path)) ||
                (Directory.Exists(generations) && Directory.EnumerateFileSystemEntries(generations).Any(path => path != staging && path != final))) throw InvalidWorkspace();
            await AbandonRestoreAsync(root, journal, staging, final, pending, token).ConfigureAwait(false);
            if (Directory.Exists(generations)) Directory.Delete(generations, recursive: false);
            return;
        }

        if (Directory.Exists(staging))
        {
            CheckNotLink(staging);
            if (Path.Exists(final) || !File.Exists(Path.Combine(staging, RestoreCompletionFileName))) throw InterruptedRestore();
            // No candidate is opened here. Full validation below precedes publishing the pointer.
            Directory.Move(staging, final);
        }
        if (!Directory.Exists(final) || !File.Exists(Path.Combine(final, RestoreCompletionFileName))) throw InterruptedRestore();
        await ValidateCompletedRestoreAsync(root, journal, token).ConfigureAwait(false);
        await PublishRecoveredPointerAsync(root, journal.NewPointer, token).ConfigureAwait(false);
        TryDeleteFile(journalPath);
    }

    private async Task ValidateCompletedRestoreAsync(string root, RestoreJournal journal, CancellationToken token)
    {
        var (_, manifest, ring, generation) = await ReadGenerationAsync(root, journal.NewPointer, token).ConfigureAwait(false);
        var completed = await ReadJsonAsync<RestoreCompletion>(Path.Combine(generation, RestoreCompletionFileName), token).ConfigureAwait(false);
        if (completed.FormatVersion != 1 || completed.OperationId != journal.OperationId || completed.GenerationId != journal.NewPointer.GenerationId ||
            completed.GenerationSha256 != await HashFileAsync(Path.Combine(generation, "generation.json"), token).ConfigureAwait(false) ||
            completed.KeyRingSha256 != await HashFileAsync(Path.Combine(generation, "keyring.json"), token).ConfigureAwait(false)) throw InvalidWorkspace();
        using var keys = KeyProtection.UnlockLocal(ring);
        var database = new EncryptedDatasetDatabase(Path.Combine(generation, "dataset.db"), keys, clock, manifest.SchemaVersion);
        await ValidateDatabaseAsync(database, keys.KeyId, token).ConfigureAwait(false);
        await using var db = database.OpenContext();
        if ((await db.Set<DatasetMetadata>().SingleAsync(token).ConfigureAwait(false)).DatasetId != journal.NewPointer.DatasetId) throw InvalidWorkspace();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        await PortableTableCodec.ValidateLogicalRowsAsync(connection, token, database.SchemaVersion).ConfigureAwait(false);
        await ValidateArchiveRelationsAsync(db, database.SchemaVersion, token).ConfigureAwait(false);
        var store = new EncryptedAssetStore(Path.Combine(generation, "assets"), keys);
        foreach (var asset in await db.Set<AssetDescriptor>().AsNoTracking().ToArrayAsync(token).ConfigureAwait(false))
        {
            if (asset.StorageObjectId != asset.Id.ToString("N") + ".dasset") throw InvalidWorkspace();
            var bytes = await store.ReadAsync(new(asset.Id, asset.KeyId, asset.CryptoProfileId, asset.PlaintextLength,
                asset.StoredLength, asset.PlaintextSha256, asset.CiphertextSha256), token).ConfigureAwait(false);
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static async Task PublishRecoveredPointerAsync(string root, WorkspacePointer pointer, CancellationToken token)
    {
        var pending = Path.Combine(root, "workspace.pending-" + pointer.GenerationId.ToString("N") + ".json");
        if (Path.Exists(pending))
        {
            if (await ReadJsonAsync<WorkspacePointer>(pending, token).ConfigureAwait(false) != pointer) throw InvalidWorkspace();
        }
        else await WriteNewJsonAsync(pending, pointer, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        File.Move(pending, Path.Combine(root, "workspace.json"), overwrite: false);
    }

    private static async Task AbandonRestoreAsync(string root, RestoreJournal journal, string staging, string final, string pending, CancellationToken token)
    {
        // A journal is untrusted input. It cannot grant deletion rights over a retained generation.
        foreach (var pointerPath in Directory.EnumerateFiles(root, "workspace*.json", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(pointerPath);
            if (name != "workspace.json" && !name.StartsWith("workspace.previous-", StringComparison.Ordinal)) continue;
            if (name == "workspace.previous-" + journal.NewPointer.GenerationId.ToString("N") + ".json") throw InvalidWorkspace();
            var pointer = await ReadJsonAsync<WorkspacePointer>(pointerPath, token).ConfigureAwait(false);
            if (!ValidPointer(pointer) || pointer.GenerationId == journal.NewPointer.GenerationId) throw InvalidWorkspace();
        }
        // Validate all descendants before a recursive delete. Journal content supplies GUIDs, never filesystem paths.
        foreach (var path in new[] { staging, final })
        {
            if (!Path.Exists(path)) continue;
            CheckRestoreTree(path);
            if (!Directory.Exists(path)) throw InvalidWorkspace();
            var ownerPath = Path.Combine(path, RestoreOwnerFileName);
            var entries = Directory.GetFileSystemEntries(path);
            // A crash can precede or interrupt the first owner-file write. No database or asset exists yet.
            var emptyPreparation = path == staging && entries.All(entry => entry == ownerPath);
            if (!emptyPreparation && await ReadJsonAsync<RestoreJournal>(ownerPath, token).ConfigureAwait(false) != journal) throw InvalidWorkspace();
            if (path == final)
            {
                var completed = await ReadJsonAsync<RestoreCompletion>(Path.Combine(path, RestoreCompletionFileName), token).ConfigureAwait(false);
                if (completed.FormatVersion != 1 || completed.OperationId != journal.OperationId || completed.GenerationId != journal.NewPointer.GenerationId)
                    throw InvalidWorkspace();
            }
        }
        if (Path.Exists(pending)) CheckNotLink(pending);
        foreach (var path in new[] { staging, final })
        {
            if (Directory.Exists(path))
            {
                if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.Combine(root, "generations"), StringComparison.OrdinalIgnoreCase) ||
                    (Path.GetFileName(path) != journal.NewPointer.GenerationId.ToString("N") && Path.GetFileName(path) != ".restoring-" + journal.NewPointer.GenerationId.ToString("N")))
                    throw InvalidWorkspace();
                Directory.Delete(path, recursive: true);
            }
        }
        File.Delete(pending);
        File.Delete(Path.Combine(root, RestoreJournalFileName));
    }

    private static bool IsUnpublishedJournalFile(string path)
    {
        const string prefix = "restore-journal.pending-";
        var name = Path.GetFileName(path);
        if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal) ||
            !Guid.TryParseExact(name[prefix.Length..^5], "N", out var id) || id == Guid.Empty) return false;
        CheckNotLink(path);
        // Preserve interrupted writes, including partial JSON. They never select or authorize deletion of a generation.
        return File.Exists(path) && new FileInfo(path).Length <= 65536;
    }

    private static void CheckRestoreTree(string path)
    {
        CheckNotLink(path);
        if (Directory.Exists(path))
            foreach (var child in Directory.EnumerateFileSystemEntries(path)) CheckRestoreTree(child);
    }

    private static bool ValidPointer(WorkspacePointer? pointer) => pointer is { FormatVersion: 1 } &&
        pointer.InstallationId != Guid.Empty && pointer.DatasetId != Guid.Empty && pointer.GenerationId != Guid.Empty;

    private static UseCaseException InterruptedRestore() => Error("WORKSPACE_RESTORE_INTERRUPTED",
        "復旧が途中で終了しています。この保存先へ同じアーカイブから復旧をやり直してください。コピー途中のデータは開いていません。");

    private static async Task<string> HashFileAsync(string path, CancellationToken token)
    {
        CheckNotLink(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
    }
}
