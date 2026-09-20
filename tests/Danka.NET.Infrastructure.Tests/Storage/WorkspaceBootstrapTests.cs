using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class WorkspaceBootstrapTests : IDisposable
{
    private const string Password = "Bootstrap-Fixture-Password-Only!";
    private readonly string root = Path.Combine(Path.GetTempPath(), "Danka.NET.BootstrapTests", Guid.NewGuid().ToString("N"));
    private readonly WorkspaceBootstrap bootstrap = new(new PasswordCredentials());
    private static WorkspaceSetup Setup => new("架空寺院の原文\U000E0100", true, "fixture-admin", "架空管理者", Password);

    public WorkspaceBootstrapTests() => Directory.CreateDirectory(root);

    [Fact, Trait("Acceptance", "T-SAFE-04")]
    public async Task EncryptedSnapshotKeepsItsCommittedStateWhileTheWorkspaceContinues()
    {
        var created = await bootstrap.CreateAsync(root, Setup);
        using var workspace = created.Workspace;
        using var gateway = new SqliteAuthenticationGateway(workspace.Database, new PasswordCredentials());
        using var session = new AuthenticationSession(gateway);
        await session.SignInAsync("fixture-admin", Password);
        var service = new HouseholdService(new SqliteWorkspaceTransactionFactory(workspace.Database), session);
        var id = Guid.NewGuid();
        await service.SaveAsync(new(Guid.NewGuid(), id, 0, new("保存時点の原文")));
        string snapshotPath;
        using (var snapshot = await WorkspaceSnapshot.CreateAsync(workspace, TimeProvider.System, CancellationToken.None))
        {
            snapshotPath = snapshot.DatabasePath;
            var sequence = snapshot.ContentSequence;
            await service.SaveAsync(new(Guid.NewGuid(), id, 1, new("保存後の変更"), "保存時点の分離試験"));
            using (var copy = snapshot.Database.OpenContext())
            {
                Assert.Equal("保存時点の原文", copy.Set<Household>().Single().DisplayNameRaw);
                Assert.Equal(sequence, copy.Set<DatasetMetadata>().Single().ContentChangeSequence);
            }
            Assert.Empty(snapshot.RecoveryRing.LocalProtectedPayload);
            using var recovered = KeyProtection.UnlockRecovery(snapshot.RecoveryRing, created.RecoveryCode);
            Assert.Equal(workspace.DatasetId, recovered.DatasetId);
            var archiveId = Guid.NewGuid();
            var archiveKey = RandomNumberGenerator.GetBytes(32);
            var wrapped = KeyProtection.WrapPortableKey(workspace.DatasetId, archiveId, archiveKey, created.RecoveryCode);
            var unwrapped = KeyProtection.UnwrapPortableKey(workspace.DatasetId, archiveId, wrapped, created.RecoveryCode);
            try
            {
                Assert.Equal(archiveKey, unwrapped);
                Assert.Throws<AuthenticationTagMismatchException>(() => KeyProtection.UnwrapPortableKey(workspace.DatasetId, Guid.NewGuid(), wrapped, created.RecoveryCode));
            }
            finally { CryptographicOperations.ZeroMemory(archiveKey); CryptographicOperations.ZeroMemory(unwrapped); }
            Assert.False((await File.ReadAllBytesAsync(snapshotPath)).AsSpan().StartsWith("SQLite format 3"u8));
            await snapshot.VerifyAssetsAsync(CancellationToken.None);
        }
        Assert.False(File.Exists(snapshotPath));
        using var current = workspace.Database.OpenContext();
        Assert.Equal("保存後の変更", current.Set<Household>().Single().DisplayNameRaw);
    }

    [Fact, Trait("Acceptance", "T-LED-01"), Trait("Acceptance", "T-AUTH-07"), Trait("Acceptance", "T-SAFE-01")]
    public async Task ExplicitCreateAndReopenPreserveIdsAndEncryptedHouseholdData()
    {
        var created = await bootstrap.CreateAsync(root, Setup);
        Guid datasetId, installationId, generationId, householdId = Guid.NewGuid();
        string generation;
        using (var workspace = created.Workspace)
        {
            datasetId = workspace.DatasetId; installationId = workspace.InstallationId; generationId = workspace.GenerationId;
            generation = workspace.GenerationDirectory;
            using var gateway = new SqliteAuthenticationGateway(workspace.Database, new PasswordCredentials());
            using var session = new AuthenticationSession(gateway);
            await session.SignInAsync("fixture-admin", Password);
            var service = new HouseholdService(new SqliteWorkspaceTransactionFactory(workspace.Database), session);
            await service.SaveAsync(new(Guid.NewGuid(), householdId, 0, new("架空世帯の秘密原文\U000E0100", NoteRaw: "IMPORT_EXPORT_FIXTURE_ONLY")));
            Assert.Equal(nameof(CreatedWorkspace), created.ToString());
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(path => !path.EndsWith("workspace.lock", StringComparison.Ordinal)))
            {
                var text = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file));
                Assert.DoesNotContain(Password, text); Assert.DoesNotContain(created.RecoveryCode, text);
                Assert.DoesNotContain("IMPORT_EXPORT_FIXTURE_ONLY", text); Assert.DoesNotContain(Setup.TempleNameRaw, text);
            }
        }
        using var reopened = await bootstrap.OpenAsync(root);
        Assert.Equal(datasetId, reopened.DatasetId); Assert.Equal(installationId, reopened.InstallationId); Assert.Equal(generationId, reopened.GenerationId);
        using (var db = reopened.Database.OpenContext())
        {
            Assert.Equal("架空世帯の秘密原文\U000E0100", db.Set<Household>().Single(value => value.Id == householdId).DisplayNameRaw);
            Assert.Equal(Setup.TempleNameRaw, db.Set<DatasetMetadata>().Single().TempleNameRaw);
            Assert.Null(db.Set<ProtectionSettings>().Single().LastRecoveryVerifiedAtUtc);
        }
        var ring = JsonSerializer.Deserialize<WrappedKeyRing>(await File.ReadAllTextAsync(Path.Combine(generation, "keyring.json")))!;
        using var recovered = KeyProtection.UnlockRecovery(ring with { LocalProtectedPayload = [] }, created.RecoveryCode);
        using var independent = new EncryptedDatasetDatabase(Path.Combine(generation, "dataset.db"), recovered).OpenContext();
        Assert.Equal(householdId, independent.Set<Household>().Single().Id);
    }

    [Fact, Trait("Acceptance", "T-ARC-04")]
    public async Task ExclusiveOwnershipRejectsASecondOpenAndIsReleasedOnDispose()
    {
        var created = await bootstrap.CreateAsync(root, Setup);
        Assert.Equal("WORKSPACE_IN_USE", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(root).AsTask())).Code);
        created.Workspace.Dispose();
        using var reopened = await bootstrap.OpenAsync(root);
        Assert.Equal(created.Workspace.GenerationId, reopened.GenerationId);
    }

    [Fact, Trait("Acceptance", "T-SAFE-11")]
    public async Task CreateNeverOverwritesExistingFilesAndInvalidInputCreatesNothing()
    {
        await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.CreateAsync(root, Setup with { AdministratorPassword = "short" }).AsTask());
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        var existing = Path.Combine(root, "keep.txt");
        await File.WriteAllTextAsync(existing, "original fixture");
        var before = SHA256.HashData(await File.ReadAllBytesAsync(existing));
        Assert.Equal("WORKSPACE_NOT_EMPTY", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.CreateAsync(root, Setup).AsTask())).Code);
        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(existing)));
        Assert.Single(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact, Trait("Acceptance", "T-SAFE-11"), Trait("Acceptance", "T-SAFE-13")]
    public async Task MissingPointerOrDatabaseIsNotReinitializedAndUnknownFormatsAreRejected()
    {
        var created = await bootstrap.CreateAsync(root, Setup);
        var generation = created.Workspace.GenerationDirectory;
        created.Workspace.Dispose();
        var pointerPath = Path.Combine(root, "workspace.json");
        var pointer = await File.ReadAllTextAsync(pointerPath);
        var database = Path.Combine(generation, "dataset.db");
        var initial = SHA256.HashData(await File.ReadAllBytesAsync(database));
        File.Delete(pointerPath);
        await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(root).AsTask());
        Assert.False(File.Exists(pointerPath));
        Assert.Equal(initial, SHA256.HashData(await File.ReadAllBytesAsync(database)));
        var unknown = JsonNode.Parse(pointer)!; unknown["FormatVersion"] = 99;
        await File.WriteAllTextAsync(pointerPath, unknown.ToJsonString());
        await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(root).AsTask());
        Assert.Equal(initial, SHA256.HashData(await File.ReadAllBytesAsync(database)));
        await File.WriteAllTextAsync(pointerPath, pointer);
        File.Move(database, database + ".fixture-copy");
        await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(root).AsTask());
        Assert.False(File.Exists(database));
        Assert.Equal(initial, SHA256.HashData(await File.ReadAllBytesAsync(database + ".fixture-copy")));
    }

    [Fact, Trait("Acceptance", "T-SAFE-11"), Trait("Acceptance", "T-SAFE-12")]
    public async Task UnexpectedTriggerOrMissingTableIsRejectedBeforeUsingTheDataset()
    {
        var created = await bootstrap.CreateAsync(root, Setup);
        using (var db = created.Workspace.Database.OpenContext())
            db.Database.ExecuteSqlRaw("CREATE TRIGGER sqliteXUnexpectedFixtureTrigger AFTER INSERT ON Household BEGIN SELECT 1; END;");
        created.Workspace.Dispose();
        Assert.Equal("SCHEMA_UNSUPPORTED", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(root).AsTask())).Code);
        var ringPath = Path.Combine(created.Workspace.GenerationDirectory, "keyring.json");
        var ring = JsonSerializer.Deserialize<WrappedKeyRing>(await File.ReadAllTextAsync(ringPath))!;
        using (var keys = KeyProtection.UnlockLocal(ring))
        using (var db = new EncryptedDatasetDatabase(Path.Combine(created.Workspace.GenerationDirectory, "dataset.db"), keys).OpenContext())
        {
            db.Database.ExecuteSqlRaw("DROP TRIGGER sqliteXUnexpectedFixtureTrigger; DROP TABLE MaintenanceRun;");
        }
        Assert.Equal("SCHEMA_UNSUPPORTED", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(root).AsTask())).Code);
    }

    [Fact, Trait("Acceptance", "T-SAFE-11")]
    public async Task CorruptKeyRingDoesNotReplaceDatabaseOrKeyMaterial()
    {
        var created = await bootstrap.CreateAsync(root, Setup);
        var generation = created.Workspace.GenerationDirectory;
        created.Workspace.Dispose();
        var ringPath = Path.Combine(generation, "keyring.json");
        var ring = JsonSerializer.Deserialize<WrappedKeyRing>(await File.ReadAllTextAsync(ringPath))!;
        ring.LocalProtectedPayload[^1] ^= 1;
        await File.WriteAllTextAsync(ringPath, JsonSerializer.Serialize(ring));
        var before = await SnapshotAsync();
        var failure = await Record.ExceptionAsync(async () => { using var unexpected = await bootstrap.OpenAsync(root); });
        Assert.Equal("WORKSPACE_INVALID", Assert.IsType<UseCaseException>(failure).Code);
        Assert.Equal(before, await SnapshotAsync());
    }

    [Fact, Trait("Acceptance", "T-ARC-04")]
    public async Task PreCanceledCreateLeavesTheSelectedFolderEmpty()
    {
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bootstrap.CreateAsync(root, Setup, cancellation.Token).AsTask());
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact, Trait("Acceptance", "T-SAFE-11")]
    public async Task RecoveryKeyMismatchAndInvalidWrappedKeyFormatsFailWithSafeErrors()
    {
        var created = await bootstrap.CreateAsync(root, Setup);
        var generation = created.Workspace.GenerationDirectory;
        using (var db = created.Workspace.Database.OpenContext())
        {
            db.Set<ProtectionSettings>().Single().RecoveryKeyId = Guid.NewGuid();
            db.SaveChanges();
        }
        created.Workspace.Dispose();
        Assert.Equal("WORKSPACE_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(root).AsTask())).Code);
        var ringPath = Path.Combine(generation, "keyring.json");
        var ring = JsonSerializer.Deserialize<WrappedKeyRing>(await File.ReadAllTextAsync(ringPath))!;
        using (var keys = KeyProtection.UnlockLocal(ring))
        using (var db = new EncryptedDatasetDatabase(Path.Combine(generation, "dataset.db"), keys).OpenContext())
        {
            db.Set<ProtectionSettings>().Single().RecoveryKeyId = ring.KeyId;
            db.SaveChanges();
        }
        foreach (var invalid in new[] { ring with { Version = 2 }, ring with { LocalProtectedPayload = [] } })
        {
            await File.WriteAllTextAsync(ringPath, JsonSerializer.Serialize(invalid));
            Assert.Equal("WORKSPACE_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(root).AsTask())).Code);
        }
    }

    private async Task<string[]> SnapshotAsync()
    {
        var rows = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            rows.Add(Path.GetRelativePath(root, file) + ":" + Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(file))));
        return rows.ToArray();
    }

    public void Dispose()
    {
        // Only this fixture's freshly generated directory is owned by the test.
        Directory.Delete(root, true);
    }
}
