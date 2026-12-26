using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class WorkspaceBackupRetentionTests
{
    [Fact, Trait("Acceptance", "T-SAFE-07")]
    public async Task MissingKeepSlotDoesNotDiscardAnOlderValidBackup()
    {
        await using var fixture = await Fixture.CreateAsync();
        var olderValid = fixture.Run(MaintenanceTrigger.Scheduled, 1);
        var missingKept = fixture.Run(MaintenanceTrigger.Scheduled, 2);
        var newest = fixture.Run(MaintenanceTrigger.Scheduled, 3);
        await fixture.CreateBackupAsync(olderValid.Id); await fixture.CreateBackupAsync(newest.Id);
        var result = await fixture.Writer.PruneAutomaticBackupsAsync(fixture.Output, newest.Id, [olderValid, missingKept, newest], 2, default);
        Assert.Equal([missingKept.Id], result.DeletedRunIds); Assert.NotNull(result.WarningCode);
        Assert.True(File.Exists(fixture.Path(olderValid.Id))); Assert.True(File.Exists(fixture.Path(newest.Id)));
    }

    [Fact, Trait("Acceptance", "T-SAFE-07")]
    public async Task VerifiedNewBackupPrunesOnlyOlderAutomaticRunsAndKeepsOtherFiles()
    {
        await using var fixture = await Fixture.CreateAsync();
        var oldest = fixture.Run(MaintenanceTrigger.Scheduled, 1);
        var retained = fixture.Run(MaintenanceTrigger.Startup, 2);
        var newest = fixture.Run(MaintenanceTrigger.Scheduled, 3);
        var manual = fixture.Run(MaintenanceTrigger.Manual, 4);
        var missing = fixture.Run(MaintenanceTrigger.Scheduled, 0);
        var mismatchedReference = fixture.Run(MaintenanceTrigger.Scheduled, 0);
        mismatchedReference = mismatchedReference with
        {
            OutputReference = System.IO.Path.Combine(fixture.Root, "previous-target", System.IO.Path.GetFileName(fixture.Path(mismatchedReference.Id)))
        };
        await fixture.CreateBackupAsync(oldest.Id);
        await fixture.CreateBackupAsync(retained.Id);
        await fixture.CreateBackupAsync(newest.Id);
        await fixture.CreateBackupAsync(manual.Id);
        await fixture.CreateBackupAsync(mismatchedReference.Id);
        var unknown = Path.Combine(fixture.Output, "notes.txt");
        var otherDataset = Path.Combine(fixture.Output, $"danka-{Guid.NewGuid():N}-{Guid.NewGuid():N}.dankabackup");
        await File.WriteAllTextAsync(unknown, "retain");
        await File.WriteAllBytesAsync(otherDataset, [1, 2, 3]);

        var result = await fixture.Writer.PruneAutomaticBackupsAsync(fixture.Output, newest.Id,
            [missing, oldest, retained, newest, manual, mismatchedReference], 2, default);

        Assert.Equal([oldest.Id, missing.Id], result.DeletedRunIds);
        Assert.Null(result.WarningCode);
        Assert.False(File.Exists(fixture.Path(oldest.Id)));
        Assert.False(File.Exists(fixture.Path(missing.Id)));
        Assert.True(File.Exists(fixture.Path(retained.Id)));
        Assert.True(File.Exists(fixture.Path(newest.Id)));
        Assert.True(File.Exists(fixture.Path(manual.Id)));
        Assert.True(File.Exists(fixture.Path(mismatchedReference.Id)));
        Assert.True(File.Exists(unknown));
        Assert.True(File.Exists(otherDataset));
    }

    [Fact, Trait("Acceptance", "T-SAFE-06")]
    public async Task ASubstitutedValidArchiveCannotAuthorizeRetention()
    {
        await using var fixture = await Fixture.CreateAsync();
        var old = fixture.Run(MaintenanceTrigger.Scheduled, 1);
        var newest = fixture.Run(MaintenanceTrigger.Scheduled, 2);
        await fixture.CreateBackupAsync(old.Id);
        await using (var staged = await fixture.Writer.StageBackupAsync(fixture.Path(newest.Id), default))
        {
            newest = newest with { VerificationJson = staged.Result.VerificationJson };
            staged.Complete();
        }
        File.Copy(fixture.Path(old.Id), fixture.Path(newest.Id), true);
        var result = await fixture.Writer.PruneAutomaticBackupsAsync(fixture.Output, newest.Id, [old, newest], 1, default);
        Assert.Equal("BACKUP_RETENTION_FAILED", result.WarningCode);
        Assert.Empty(result.DeletedRunIds);
        Assert.True(File.Exists(fixture.Path(old.Id)));
    }

    [Fact]
    public async Task CorruptNewBackupPreventsEveryRetentionDeletion()
    {
        await using var fixture = await Fixture.CreateAsync();
        var old = fixture.Run(MaintenanceTrigger.Scheduled, 1);
        var newest = fixture.Run(MaintenanceTrigger.Scheduled, 2);
        await fixture.CreateBackupAsync(old.Id);
        await fixture.CreateBackupAsync(newest.Id);
        await File.WriteAllBytesAsync(fixture.Path(newest.Id), [0, 1, 2, 3]);

        var result = await fixture.Writer.PruneAutomaticBackupsAsync(fixture.Output, newest.Id, [old, newest], 1, default);

        Assert.Empty(result.DeletedRunIds);
        Assert.Equal("BACKUP_RETENTION_FAILED", result.WarningCode);
        Assert.True(File.Exists(fixture.Path(old.Id)));
    }

    [Fact, Trait("Acceptance", "T-SAFE-06"), Trait("Acceptance", "T-SAFE-07")]
    public async Task CancellationAndPartialFailureReportOnlyCompletedDeletions()
    {
        await using var fixture = await Fixture.CreateAsync();
        var blockedOldest = fixture.Run(MaintenanceTrigger.Scheduled, 1);
        var deletedBeforeFailure = fixture.Run(MaintenanceTrigger.Scheduled, 2);
        var newest = fixture.Run(MaintenanceTrigger.Scheduled, 3);
        await fixture.CreateBackupAsync(blockedOldest.Id);
        await fixture.CreateBackupAsync(deletedBeforeFailure.Id);
        await fixture.CreateBackupAsync(newest.Id);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();

        var cancelledResult = await fixture.Writer.PruneAutomaticBackupsAsync(fixture.Output, newest.Id,
            [blockedOldest, deletedBeforeFailure, newest], 1, cancelled.Token);

        Assert.Empty(cancelledResult.DeletedRunIds);
        Assert.Equal("BACKUP_RETENTION_CANCELLED", cancelledResult.WarningCode);
        Assert.True(File.Exists(fixture.Path(blockedOldest.Id)));
        Assert.True(File.Exists(fixture.Path(deletedBeforeFailure.Id)));
        using var held = new FileStream(fixture.Path(blockedOldest.Id), FileMode.Open, FileAccess.Read, FileShare.Read);

        var failedResult = await fixture.Writer.PruneAutomaticBackupsAsync(fixture.Output, newest.Id,
            [blockedOldest, deletedBeforeFailure, newest], 1, default);

        Assert.Equal([deletedBeforeFailure.Id], failedResult.DeletedRunIds);
        Assert.Equal("BACKUP_RETENTION_FAILED", failedResult.WarningCode);
        Assert.True(File.Exists(fixture.Path(blockedOldest.Id)));
        Assert.True(File.Exists(fixture.Path(newest.Id)));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private static readonly DateTimeOffset Start = new(2026, 9, 22, 0, 0, 0, TimeSpan.Zero);
        internal string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Danka.NET.RetentionTests", Guid.NewGuid().ToString("N"));
        internal string Output => System.IO.Path.Combine(Root, "output");
        internal LocalWorkspaceManager Manager { get; }
        internal WorkspaceArchiveWriter Writer { get; }
        private Guid datasetId;

        private Fixture()
        {
            var passwords = new PasswordCredentials();
            Manager = new(new WorkspaceBootstrap(passwords), passwords);
            Writer = new(Manager);
        }

        internal static async Task<Fixture> CreateAsync()
        {
            var fixture = new Fixture();
            try
            {
                Directory.CreateDirectory(fixture.Root);
                Directory.CreateDirectory(fixture.Output);
                var data = System.IO.Path.Combine(fixture.Root, "workspace"); Directory.CreateDirectory(data);
                await fixture.Manager.CreateAsync(data,
                    new("保持試験", true, "admin", "保持管理者", "Backup-Retention-Fixture-Password!"));
                fixture.datasetId = await fixture.Manager.UseWorkspaceAsync((workspace, _) => ValueTask.FromResult(workspace.DatasetId), default);
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }

        internal MaintenanceRunDetails Run(MaintenanceTrigger trigger, int minute)
        {
            var id = Guid.NewGuid();
            return new(id, MaintenanceKind.Backup, trigger, MaintenanceStatus.Succeeded, 0, Start.AddMinutes(minute), Start.AddMinutes(minute), Path(id), null);
        }

        internal string Path(Guid runId) => System.IO.Path.Combine(Output, $"danka-{datasetId:N}-{runId:N}.dankabackup");

        internal async Task CreateBackupAsync(Guid runId)
        {
            await using var staged = await Writer.StageBackupAsync(Path(runId), default);
            staged.Complete();
        }

        public async ValueTask DisposeAsync()
        {
            await Manager.DisposeAsync();
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
    }
}
