using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class WorkspaceArchiveWriterTests
{
    [Fact, Trait("Acceptance", "T-SAFE-04"), Trait("Acceptance", "T-SAFE-06")]
    public async Task BackupCanBeReadWithoutDpapiAndContainsItsDatabaseAndEveryRegisteredAsset()
    {
        await using var fixture = await Fixture.CreateAsync();
        var path = Path.Combine(fixture.Output, "snapshot.dankabackup");
        var service = new WorkspaceProtectionService(fixture.Manager, fixture.Session, new WorkspaceArchiveWriter(fixture.Manager), fixture.Manager);
        var result = await service.BackupAsync(path);
        Assert.Equal(new FileInfo(path).Length, result.BytesWritten);
        var verify = Path.Combine(fixture.Root, "verify"); Directory.CreateDirectory(verify);
        var assets = Path.Combine(verify, "assets"); Directory.CreateDirectory(assets);
        ArchiveDatasetManifest? manifest = null;
        using var input = File.OpenRead(path);
        var header = await ProtectedArchive.ReadHeaderAsync(input);
        Assert.Equal(ArchiveKind.Backup, header.Kind);
        var ring = new WrappedKeyRing { DatasetId = header.DatasetId, KeyId = header.KeyId, RecoveryWrappedPayload = header.WrappedKeyMaterial };
        Assert.Empty(ring.LocalProtectedPayload);
        using var keys = KeyProtection.UnlockRecovery(ring, fixture.RecoveryCode);
        var backupKey = keys.BackupKey.ToArray();
        try
        {
            await ProtectedArchive.ReadAsync(input, header, backupKey, async (name, content, token) =>
            {
                if (name == "dataset.json") { manifest = await JsonSerializer.DeserializeAsync<ArchiveDatasetManifest>(content, cancellationToken: token); return; }
                var target = name switch
                {
                    "database/data.db" => Path.Combine(verify, "dataset.db"),
                    var asset when asset == "assets/" + fixture.Asset.AssetId.ToString("N") + ".dasset" => Path.Combine(assets, fixture.Asset.AssetId.ToString("N") + ".dasset"),
                    _ => throw new InvalidDataException("Unexpected fixture entry.")
                };
                await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await content.CopyToAsync(output, token);
            });
        }
        finally { CryptographicOperations.ZeroMemory(backupKey); }
        Assert.NotNull(manifest); Assert.Equal("Complete", manifest.CompletenessStatus);
        Assert.Equal(33, manifest.Entities.Count); Assert.Equal(2, manifest.Files.Count);
        Assert.Equal(MapRevision.CurrentSchemaVersion, manifest.MapSchemaVersion);
        Assert.Equal(result.SnapshotContentSequence, manifest.SnapshotContentSequence);
        Assert.Equal(1, manifest.Entities.Single(row => row.Table == nameof(Household)).Rows);
        using (var db = new EncryptedDatasetDatabase(Path.Combine(verify, "dataset.db"), keys).OpenContext())
            Assert.Equal(Fixture.RawName, db.Set<Household>().Single().DisplayNameRaw);
        var original = await new EncryptedAssetStore(assets, keys).ReadAsync(fixture.Asset);
        Assert.Equal(Fixture.AssetBytes, original); CryptographicOperations.ZeroMemory(original);
        Assert.DoesNotContain(Fixture.RawName, Encoding.UTF8.GetString(await File.ReadAllBytesAsync(path)));
        Assert.DoesNotContain(fixture.RecoveryCode, Encoding.UTF8.GetString(await File.ReadAllBytesAsync(path)));
        var before = SHA256.HashData(await File.ReadAllBytesAsync(path));
        await Assert.ThrowsAnyAsync<Exception>(() => service.BackupAsync(path).AsTask());
        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(path)));
        Assert.Empty(Directory.GetFiles(fixture.Output, "*.tmp"));
    }

    [Fact, Trait("Acceptance", "T-SAFE-07")]
    public async Task LockAfterArchiveVerificationPreventsFinalPromotionAndRemovesTheTemporaryFile()
    {
        await using var fixture = await Fixture.CreateAsync();
        var service = new WorkspaceProtectionService(fixture.Manager, fixture.Session,
            new LockAfterStage(new WorkspaceArchiveWriter(fixture.Manager), fixture.Session), fixture.Manager);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.BackupAsync(Path.Combine(fixture.Output, "cancelled.dankabackup")).AsTask());
        Assert.Empty(Directory.GetFiles(fixture.Output));
        Assert.True(fixture.Manager.IsOpen);
    }

    private sealed class LockAfterStage(IWorkspaceArchiveWriter inner, AuthenticationSession session) : IWorkspaceArchiveWriter
    {
        public ValueTask<bool> IsBackupDirectoryAvailableAsync(string directory, CancellationToken token) =>
            inner.IsBackupDirectoryAvailableAsync(directory, token);

        public async ValueTask<IStagedWorkspaceArchive> StageBackupAsync(string destination, CancellationToken cancellationToken)
        {
            var result = await inner.StageBackupAsync(destination, cancellationToken);
            session.Lock(); return result;
        }
        public ValueTask<IStagedWorkspaceArchive> StagePortableAsync(string destination, string recoveryCode, CancellationToken cancellationToken) =>
            inner.StagePortableAsync(destination, recoveryCode, cancellationToken);
        public ValueTask<BackupRetentionResult> PruneAutomaticBackupsAsync(string directory, Guid newestRunId,
            IReadOnlyList<MaintenanceRunDetails> completedRuns, int retainedCount, CancellationToken cancellationToken) =>
            inner.PruneAutomaticBackupsAsync(directory, newestRunId, completedRuns, retainedCount, cancellationToken);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        internal const string RawName = "架空保存世帯\U000E0100";
        internal static readonly byte[] AssetBytes = "private original fixture asset"u8.ToArray();
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "Danka.NET.ArchiveTests", Guid.NewGuid().ToString("N"));
        internal string Output => Path.Combine(Root, "output");
        internal LocalWorkspaceManager Manager { get; }
        internal AuthenticationSession Session { get; }
        internal string RecoveryCode { get; private set; } = string.Empty;
        internal StoredAsset Asset { get; private set; } = null!;
        private Fixture()
        {
            var passwords = new PasswordCredentials();
            Manager = new(new WorkspaceBootstrap(passwords), passwords);
            Session = new(Manager);
        }
        internal static async Task<Fixture> CreateAsync()
        {
            var fixture = new Fixture();
            try
            {
                var workspace = Path.Combine(fixture.Root, "workspace"); Directory.CreateDirectory(workspace); Directory.CreateDirectory(fixture.Output);
                var result = await fixture.Manager.CreateAsync(workspace, new("架空保存試験", true, "admin", "架空管理者", "Archive-Fixture-Password-Only!"));
                fixture.RecoveryCode = result.RecoveryCode;
                await fixture.Session.SignInAsync("admin", "Archive-Fixture-Password-Only!");
                await new HouseholdService(fixture.Manager, fixture.Session).SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new(RawName)));
                fixture.Asset = await fixture.Manager.WriteAsync(Guid.NewGuid(), AssetBytes);
                await fixture.Manager.UseWorkspaceAsync(async (handle, token) =>
                {
                    await using var db = handle.Database.OpenContext();
                    var asset = fixture.Asset;
                    db.Add(new AssetDescriptor
                    {
                        Id = asset.AssetId, StorageObjectId = asset.AssetId.ToString("N") + ".dasset", Kind = AssetKind.OriginalImage,
                        MediaType = "application/octet-stream", OriginalFileNameRaw = "架空原資料", KeyId = asset.KeyId, CryptoProfileId = asset.CryptoProfileId,
                        PlaintextLength = asset.PlaintextLength, StoredLength = asset.StoredLength, PlaintextSha256 = asset.PlaintextSha256,
                        CiphertextSha256 = asset.CiphertextSha256, MetadataPolicy = MetadataPolicy.PreservedInternal
                    });
                    db.Set<DatasetMetadata>().Single().ContentChangeSequence++;
                    await db.SaveChangesAsync(token); return true;
                }, default);
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }
        public async ValueTask DisposeAsync()
        {
            Session.Dispose(); await Manager.DisposeAsync();
            if (Directory.Exists(Root)) Directory.Delete(Root, true); // Only this fixture's unique directory.
        }
    }
}
