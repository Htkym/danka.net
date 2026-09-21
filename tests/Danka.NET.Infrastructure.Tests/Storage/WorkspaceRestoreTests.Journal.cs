using Danka.NET.Application.Common;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed partial class WorkspaceRestoreTests
{
    [Fact, Trait("Acceptance", "T-SAFE-13")]
    public async Task ReplayedJournalAfterManualRollbackCannotDeletePreviouslyPublishedGeneration()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        var archive = await fixture.CreateArchiveAsync(portable: false);
        var target = Path.Combine(fixture.Root, "rollback"); Directory.CreateDirectory(target);
        var bootstrap = new WorkspaceBootstrap(new PasswordCredentials());
        var old = await bootstrap.CreateAsync(target, new("退避元", true, "old", "旧管理者", ExistingPassword)); old.Workspace.Dispose();
        var restored = await bootstrap.RestoreAsync(target, new(archive, fixture.RecoveryCode, "admin", ReplacementPassword, "初回復旧", true, "old", ExistingPassword));
        var published = restored.Workspace.GenerationDirectory;
        var publishedId = restored.Workspace.GenerationId;
        restored.Workspace.Dispose();
        var publishedFiles = Directory.GetFiles(published, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
        var priorPointer = await File.ReadAllBytesAsync(Path.Combine(target, "workspace.previous-" + publishedId.ToString("N") + ".json"));
        await File.WriteAllBytesAsync(Path.Combine(target, "workspace.json"), priorPointer);
        File.Copy(Path.Combine(published, "restore.owner.json"), Path.Combine(target, "restore-journal.json"));
        await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.RestoreAsync(target,
            new(archive, fixture.RecoveryCode, "admin", ReplacementPassword, "手動復帰後再試行", true, "old", ExistingPassword)).AsTask());
        foreach (var entry in publishedFiles) Assert.Equal(entry.Value, await File.ReadAllBytesAsync(entry.Key));
        Assert.Equal(priorPointer, await File.ReadAllBytesAsync(Path.Combine(target, "workspace.json")));
    }

    [Theory, Trait("Acceptance", "T-SAFE-13")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForgedJournalCannotDeleteAnOldGeneration(bool retainPreviousPointer)
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        var archive = await fixture.CreateArchiveAsync(portable: false);
        var target = Path.Combine(fixture.Root, "retained"); Directory.CreateDirectory(target);
        var bootstrap = new WorkspaceBootstrap(new PasswordCredentials());
        var original = await bootstrap.CreateAsync(target, new("退避対象", true, "old", "旧管理者", ExistingPassword));
        var oldPath = original.Workspace.GenerationDirectory;
        original.Workspace.Dispose();
        var oldPointer = System.Text.Json.JsonSerializer.Deserialize<WorkspacePointer>(await File.ReadAllTextAsync(Path.Combine(target, "workspace.json")))!;
        var restored = await bootstrap.RestoreAsync(target, new(archive, fixture.RecoveryCode, "admin", ReplacementPassword, "初回復旧", true, "old", ExistingPassword));
        restored.Workspace.Dispose();
        var pointerBytes = await File.ReadAllBytesAsync(Path.Combine(target, "workspace.json"));
        var current = System.Text.Json.JsonSerializer.Deserialize<WorkspacePointer>(pointerBytes)!;
        if (!retainPreviousPointer) File.Delete(Path.Combine(target, "workspace.previous-" + current.GenerationId.ToString("N") + ".json"));
        var before = Directory.GetFiles(oldPath, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
        var forged = new RestoreJournal(1, Guid.NewGuid(), oldPointer, current);
        await File.WriteAllTextAsync(Path.Combine(target, "restore-journal.json"), System.Text.Json.JsonSerializer.Serialize(forged));
        await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.RestoreAsync(target,
            new(archive, fixture.RecoveryCode, "admin", ReplacementPassword, "再試行", true, "admin", ReplacementPassword)).AsTask());
        Assert.Equal(pointerBytes, await File.ReadAllBytesAsync(Path.Combine(target, "workspace.json")));
        foreach (var entry in before) Assert.Equal(entry.Value, await File.ReadAllBytesAsync(entry.Key));
    }

    [Fact, Trait("Acceptance", "T-SAFE-13")]
    public async Task RetryPreservesUnpublishedPartialJournalWithoutTreatingItAsAGeneration()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        var archive = await fixture.CreateArchiveAsync(portable: false);
        var target = Path.Combine(fixture.Root, "partial-journal"); Directory.CreateDirectory(target);
        var pending = Path.Combine(target, "restore-journal.pending-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(pending, "{");
        var bootstrap = new WorkspaceBootstrap(new PasswordCredentials());
        var restored = await bootstrap.RestoreAsync(target, new(archive, fixture.RecoveryCode, "admin", ReplacementPassword, "記録前中断の再試行"));
        using var workspace = restored.Workspace;
        Assert.Equal("{", await File.ReadAllTextAsync(pending));
        Assert.True(File.Exists(Path.Combine(target, "workspace.json")));
    }

    [Fact, Trait("Acceptance", "T-SAFE-13")]
    public async Task UnacknowledgedPortableCodeDoesNotPublishAndInterruptedFreshCopyCanBeRetried()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        var archive = await fixture.CreateArchiveAsync(portable: true);
        var target = Path.Combine(fixture.Root, "rejected"); Directory.CreateDirectory(target);
        var interrupted = Path.Combine(fixture.Root, "interrupted"); Directory.CreateDirectory(interrupted);
        var setup = new Danka.NET.Application.Storage.WorkspaceRestoreSetup(archive, fixture.RecoveryCode, "admin", ReplacementPassword, "確認拒否試験");
        var bootstrap = new WorkspaceBootstrap(new PasswordCredentials())
        {
            RestoreCheckpoint = stage =>
            {
                if (stage == "Preparing") CopyInterruptedFiles(target, interrupted);
            }
        };
        var called = false;
        var error = await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.RestoreAsync(target, setup, confirmRecoveryCode: (code, token) =>
        {
            called = true;
            Assert.NotEqual(fixture.RecoveryCode, code);
            Assert.False(File.Exists(Path.Combine(target, "workspace.json")));
            Assert.Empty(Directory.GetFiles(target, "restore.complete.json", SearchOption.AllDirectories));
            return ValueTask.FromResult(false);
        }).AsTask());
        Assert.True(called);
        Assert.Equal("RESTORE_RECOVERY_CODE_REQUIRED", error.Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));

        var restart = new WorkspaceBootstrap(new PasswordCredentials());
        error = await Assert.ThrowsAsync<UseCaseException>(() => restart.OpenAsync(interrupted).AsTask());
        Assert.Equal("WORKSPACE_RESTORE_INTERRUPTED", error.Code);
        Assert.False(File.Exists(Path.Combine(interrupted, "workspace.json")));
        var restored = await restart.RestoreAsync(interrupted, setup, confirmRecoveryCode: ConfirmRecoveryCode);
        using var workspace = restored.Workspace;
        Assert.True(restored.RecoveryCodeAcknowledged);
        Assert.False(File.Exists(Path.Combine(interrupted, "restore-journal.json")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(interrupted, "generations"), ".restoring-*"));
    }

    [Fact, Trait("Acceptance", "T-SAFE-13")]
    public async Task CorruptCompletionMarkerCannotPublishVerifiedFreshGeneration()
    {
        await using var fixture = await RestoreFixture.CreateAsync();
        var archive = await fixture.CreateArchiveAsync(portable: true);
        var target = Path.Combine(fixture.Root, "live"); Directory.CreateDirectory(target);
        var interrupted = Path.Combine(fixture.Root, "interrupted"); Directory.CreateDirectory(interrupted);
        var bootstrap = new WorkspaceBootstrap(new PasswordCredentials())
        {
            RestoreCheckpoint = stage => { if (stage == "Verified") CopyInterruptedFiles(target, interrupted); }
        };
        var restored = await bootstrap.RestoreAsync(target, new(archive, fixture.RecoveryCode, "admin", ReplacementPassword, "完了印試験"), confirmRecoveryCode: ConfirmRecoveryCode);
        restored.Workspace.Dispose();
        var marker = Assert.Single(Directory.GetFiles(interrupted, "restore.complete.json", SearchOption.AllDirectories));
        var text = await File.ReadAllTextAsync(marker);
        await File.WriteAllTextAsync(marker, text.Replace("GenerationSha256", "InvalidHash", StringComparison.Ordinal));
        var restart = new WorkspaceBootstrap(new PasswordCredentials());
        Assert.Equal("WORKSPACE_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => restart.OpenAsync(interrupted).AsTask())).Code);
        Assert.False(File.Exists(Path.Combine(interrupted, "workspace.json")));
    }

    private static void CopyInterruptedFiles(string source, string target)
    {
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            if (Path.GetFileName(file) != "workspace.lock") File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)));
    }
}
