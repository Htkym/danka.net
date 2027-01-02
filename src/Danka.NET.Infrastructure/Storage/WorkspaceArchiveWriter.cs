using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Creates a verified archive in a temporary output. The Application layer owns authorization and final promotion.</summary>
public sealed partial class WorkspaceArchiveWriter(LocalWorkspaceManager workspaces, TimeProvider? timeProvider = null) : IWorkspaceArchiveWriter
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public ValueTask<IStagedWorkspaceArchive> StageBackupAsync(string destination, CancellationToken cancellationToken) =>
        StageAsync(destination, ArchiveKind.Backup, null, cancellationToken);

    public ValueTask<IStagedWorkspaceArchive> StagePortableAsync(string destination, string recoveryCode, CancellationToken cancellationToken) =>
        StageAsync(destination, ArchiveKind.PortableExport, recoveryCode, cancellationToken);

    private ValueTask<IStagedWorkspaceArchive> StageAsync(string destination, ArchiveKind kind, string? recoveryCode, CancellationToken token) =>
        new(Task.Run(async () => await workspaces.UseWorkspaceAsync((workspace, cancellation) =>
            PrepareAsync(workspace, destination, kind, recoveryCode, cancellation), token).ConfigureAwait(false), token));

    private async ValueTask<IStagedWorkspaceArchive> PrepareAsync(WorkspaceHandle workspace, string destination, ArchiveKind kind, string? recoveryCode, CancellationToken token)
    {
        ValidateDestination(workspace, destination, kind);
        var archiveId = Guid.NewGuid();
        byte[]? key = null;
        byte[]? manifestBytes = null;
        IStagedOutputFile? staged = null;
        try
        {
            using var snapshot = await WorkspaceSnapshot.CreateAsync(workspace, clock, token).ConfigureAwait(false);
            if (snapshot.Assets.Any(asset => asset.StorageObjectId != asset.Id.ToString("N") + ".dasset"
                || asset.KeyId != workspace.Keys.KeyId || asset.CryptoProfileId != AuthenticatedEnvelope.Profile))
                throw new InvalidDataException("Invalid asset storage reference.");
            ArchiveHeader header;
            if (kind == ArchiveKind.Backup)
            {
                key = workspace.Keys.BackupKey.ToArray();
                header = new(1, kind, archiveId, workspace.DatasetId, workspace.Keys.KeyId, ProtectedArchive.Profile,
                    snapshot.RecoveryRing.RecoveryWrappedPayload.ToArray());
            }
            else
            {
                // An existing recovery code must unlock this dataset before it can protect a portable archive key.
                using var recovered = KeyProtection.UnlockRecovery(snapshot.RecoveryRing, recoveryCode ?? string.Empty);
                if (!CryptographicOperations.FixedTimeEquals(recovered.DatabaseKey, workspace.Keys.DatabaseKey) ||
                    !CryptographicOperations.FixedTimeEquals(recovered.AssetKey, workspace.Keys.AssetKey) ||
                    !CryptographicOperations.FixedTimeEquals(recovered.BackupKey, workspace.Keys.BackupKey))
                    throw new CryptographicException("Recovery keys do not match the open dataset.");
                key = RandomNumberGenerator.GetBytes(32);
                header = new(1, kind, archiveId, workspace.DatasetId, archiveId, ProtectedArchive.Profile,
                    KeyProtection.WrapPortableKey(workspace.DatasetId, archiveId, key, recoveryCode!));
            }

            var manifest = await DescribeAsync(snapshot, header, token).ConfigureAwait(false);
            manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
            long length = 0;
            string? verification = null;
            staged = await new OutputFileStore().StageStreamAsync(destination, async (stream, cancellation) =>
            {
                var sources = new List<ArchiveSourceEntry>
                {
                    new("dataset.json", (output, ct) => output.WriteAsync(manifestBytes, ct).AsTask())
                };
                if (kind == ArchiveKind.Backup)
                {
                    var database = manifest.Files.Single(file => file.Purpose == "Database");
                    sources.Add(new(database.Path, (output, ct) => CopyVerifiedAsync(snapshot.DatabasePath, database, output, ct)));
                    foreach (var asset in manifest.Files.Where(file => file.AssetId is not null))
                    {
                        var path = Path.Combine(snapshot.AssetDirectory, asset.AssetId!.Value.ToString("N") + ".dasset");
                        sources.Add(new(asset.Path, (output, ct) => CopyVerifiedAsync(path, asset, output, ct)));
                    }
                    await ProtectedArchive.WriteAsync(stream, header, key, sources, cancellation).ConfigureAwait(false);
                }
                else
                {
                    await using var db = snapshot.Database.OpenContext();
                    sources.AddRange(PortableTableCodec.CreateSources((SqliteConnection)db.Database.GetDbConnection()));
                    var readme = Encoding.UTF8.GetBytes("Danka.NET portable-v1\nJSONL preserves raw values, identifiers and relations. CSV is formula-safe for reading and is not a lossless import format.\nSee dataset.json, schema/portable-v1.json and the authenticated container manifest for the full inventory and omitted authentication state.\n");
                    sources.Add(new("readme.txt", (output, ct) => output.WriteAsync(readme, ct).AsTask()));
                    var assets = new EncryptedAssetStore(snapshot.AssetDirectory, workspace.Keys);
                    foreach (var descriptor in snapshot.Assets)
                    {
                        sources.Add(new("assets/" + descriptor.Id.ToString("N") + ".bin", async (output, ct) =>
                        {
                            var bytes = await assets.ReadAsync(new(descriptor.Id, descriptor.KeyId, descriptor.CryptoProfileId, descriptor.PlaintextLength,
                                descriptor.StoredLength, descriptor.PlaintextSha256, descriptor.CiphertextSha256), ct).ConfigureAwait(false);
                            try { await output.WriteAsync(bytes, ct).ConfigureAwait(false); }
                            finally { CryptographicOperations.ZeroMemory(bytes); }
                        }));
                    }
                    await ProtectedArchive.WriteAsync(stream, header, key, sources, cancellation).ConfigureAwait(false);
                }
                length = stream.Length;
                if (kind == ArchiveKind.Backup) verification = ProtectedArchive.BackupVerification(stream, workspace.DatasetId, key, cancellation);
                await ProtectedArchive.ReadAsync(stream, header, key, static (_, input, ct) => input.CopyToAsync(Stream.Null, ct), cancellation).ConfigureAwait(false);
            }, token).ConfigureAwait(false);
            return new StagedArchive(staged, new(archiveId, workspace.DatasetId, snapshot.ContentSequence, length, verification));
        }
        catch
        {
            if (staged is not null) await staged.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
            if (manifestBytes is not null) CryptographicOperations.ZeroMemory(manifestBytes);
        }
    }

    private async ValueTask<ArchiveDatasetManifest> DescribeAsync(WorkspaceSnapshot snapshot, ArchiveHeader header, CancellationToken token)
    {
        ArchiveTableCount[] tables;
        ArchiveMapRevision[] revisions;
        Dictionary<string, int> templates;
        await using (var db = snapshot.Database.OpenContext())
        {
            DatasetSchemaValidator.Validate(db);
            var inventory = await PortableTableCodec.InspectAsync((SqliteConnection)db.Database.GetDbConnection(), token).ConfigureAwait(false);
            tables = inventory.Select(table => new ArchiveTableCount(table.Table, table.Rows, table.DeletedRows, table.States)).ToArray();
            revisions = (await db.Set<MapRevision>().AsNoTracking().OrderBy(row => row.MapDocumentId).ThenBy(row => row.Version).ToArrayAsync(token).ConfigureAwait(false))
                .Select(row => new ArchiveMapRevision(row.Id, row.MapDocumentId, row.Version, row.Status.ToString())).ToArray();
            templates = await db.Set<GuideTemplateSettings>().AsNoTracking().ToDictionaryAsync(row => row.TemplateId, row => row.TemplateVersion, token).ConfigureAwait(false);
        }
        var files = snapshot.Assets.OrderBy(row => row.Id).Select(row => header.Kind == ArchiveKind.Backup
            ? new ArchiveFileReference("assets/" + row.Id.ToString("N") + ".dasset", "EncryptedAsset", row.Id, row.StoredLength, row.CiphertextSha256)
            : new ArchiveFileReference("assets/" + row.Id.ToString("N") + ".bin", "Asset", row.Id, row.PlaintextLength, row.PlaintextSha256)).ToList();
        if (header.Kind == ArchiveKind.Backup)
        {
            await using var file = OpenRead(snapshot.DatabasePath);
            files.Insert(0, new("database/data.db", "Database", null, file.Length, Convert.ToHexString(await SHA256.HashDataAsync(file, token).ConfigureAwait(false))));
        }
        string[] omissions = header.Kind == ArchiveKind.Backup ? ["LocalProtectedPayload", "RecoveryCodePlaintext"] :
            ["AppUser.CredentialHash", "AppUser.CredentialProfileVersion", "AppUser.CredentialUpdatedAtUtc", "AppUser.FailedAttemptCount", "AppUser.LockoutUntilUtc", "AppUser.SecurityVersion",
             "AuditEvent.BeforeAfterJson.AuthenticationState", "DatasetKeys", "LocalProtectedPayload", "RecoveryCodePlaintext"];
        var applicationVersion = typeof(WorkspaceArchiveWriter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";
        return new(1, header.Kind, header.ArchiveId, header.DatasetId, clock.GetUtcNow(), applicationVersion, DatasetMetadata.CurrentSchemaVersion, MapRevision.CurrentSchemaVersion,
            EncryptedSqlite.CryptoProfile, snapshot.ContentSequence, snapshot.AuditSequence, tables, revisions, templates, files, omissions, "Complete");
    }

    private static async Task CopyVerifiedAsync(string path, ArchiveFileReference expected, Stream output, CancellationToken token)
    {
        await using var input = OpenRead(path);
        if (input.Length != expected.Length) throw new InvalidDataException("Archive source length changed.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long length = 0;
        try
        {
            int read;
            while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                length = checked(length + read);
                if (length > expected.Length) throw new InvalidDataException("Archive source length changed.");
                hash.AppendData(buffer.AsSpan(0, read));
                await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            }
            if (length != expected.Length || !Convert.ToHexString(hash.GetHashAndReset()).Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Archive source integrity changed.");
        }
        finally { CryptographicOperations.ZeroMemory(buffer); }
    }

    private static FileStream OpenRead(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked archive source.");
        return new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    private static void ValidateDestination(WorkspaceHandle workspace, string destination, ArchiveKind kind)
    {
        var full = Path.GetFullPath(destination);
        var extension = kind == ArchiveKind.Backup ? ".dankabackup" : ".dankaexport";
        var root = Path.TrimEndingDirectorySeparator(workspace.DirectoryPath) + Path.DirectorySeparatorChar;
        if (!Path.IsPathFullyQualified(destination) || full.StartsWith(@"\\", StringComparison.Ordinal) ||
            !Path.GetExtension(full).Equals(extension, StringComparison.OrdinalIgnoreCase) || full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
            new DriveInfo(Path.GetPathRoot(full)!).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new UseCaseException("ARCHIVE_PATH_INVALID", "現用の保存先とは別の、このPC内のフォルダーを選んでください。");
    }

    private sealed class StagedArchive(IStagedOutputFile output, WorkspaceArchiveResult result) : IStagedWorkspaceArchive
    {
        public WorkspaceArchiveResult Result => result;
        public void Complete() => output.Complete();
        public void Complete(Action persist) => output.Complete(persist);
        public ValueTask DisposeAsync() => output.DisposeAsync();
    }
}
