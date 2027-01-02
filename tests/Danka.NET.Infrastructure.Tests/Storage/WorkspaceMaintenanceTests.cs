using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class WorkspaceMaintenanceTests
{
    [Fact]
    public async Task RecoveryCheckIsReadOnlyAndDeepInspectionReadsTheBackupPayload()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ConfigureAsync();
        var sequence = await fixture.SequenceAsync();
        Assert.False(await fixture.Service.VerifyRecoveryCodeAsync("invalid"));
        Assert.False(await fixture.Service.VerifyRecoveryCodeAsync(new string('0', 64)));
        Assert.True(await fixture.Service.VerifyRecoveryCodeAsync(fixture.Code));
        Assert.Equal(sequence, await fixture.SequenceAsync());
        Assert.Equal(AutomaticBackupState.Succeeded, (await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Startup)).State);
        var backup = Assert.Single((await fixture.Service.GetOverviewAsync()).Runs);
        Assert.NotNull(backup.VerificationJson);
        Assert.Equal(1, await fixture.Service.VerifyIntegrityAsync());
        var data = await File.ReadAllBytesAsync(backup.OutputReference!);
        data[data.Length / 2] ^= 1;
        await File.WriteAllBytesAsync(backup.OutputReference!, data);
        await Assert.ThrowsAnyAsync<Exception>(() => fixture.Service.VerifyIntegrityAsync().AsTask());
        Assert.True(File.Exists(backup.OutputReference));
    }

    [Fact, Trait("Acceptance", "T-AUTH-04")]
    public async Task ShorterSavedAutoLockExpiresCurrentSessionAndAppliesAfterRelogin()
    {
        await using var fixture = await Fixture.CreateAsync();
        var configuration = (await fixture.Service.GetOverviewAsync()).Configuration;
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        await fixture.Service.SaveConfigurationAsync(new(Guid.NewGuid(), configuration.Revision, null,
            configuration.BackupIntervalMinutes, configuration.RetainedBackupCount, 1));
        Assert.Null(fixture.Session.Current);
        await fixture.Session.SignInAsync("admin", Fixture.Password);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(fixture.Session.Current);
    }

    [Fact, Trait("Acceptance", "T-AUTH-04")]
    public async Task OldConfigurationReceiptCannotLengthenCurrentIdleTimeout()
    {
        await using var fixture = await Fixture.CreateAsync();
        var initial = (await fixture.Service.GetOverviewAsync()).Configuration;
        var old = new SaveProtectionConfiguration(Guid.NewGuid(), initial.Revision, null,
            initial.BackupIntervalMinutes, initial.RetainedBackupCount, 60);
        var first = await fixture.Service.SaveConfigurationAsync(old);
        await fixture.Service.SaveConfigurationAsync(new(Guid.NewGuid(), first.Revision, null,
            first.BackupIntervalMinutes, first.RetainedBackupCount, 1));

        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() => fixture.Service.SaveConfigurationAsync(old).AsTask())).Code);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(fixture.Session.Current);
    }

    [Fact, Trait("Acceptance", "T-AUTH-04")]
    public async Task CommittedShortTimeoutSurvivesFailureToReadBackSettings()
    {
        await using var fixture = await Fixture.CreateAsync();
        var initial = (await fixture.Service.GetOverviewAsync()).Configuration;
        var service = new WorkspaceProtectionService(new FailReadback(fixture.Manager), fixture.Session,
            fixture.Writer, fixture.Manager, fixture.Clock);
        await Assert.ThrowsAsync<IOException>(() => service.SaveConfigurationAsync(new(Guid.NewGuid(), initial.Revision, null,
            initial.BackupIntervalMinutes, initial.RetainedBackupCount, 1)).AsTask());
        Assert.Equal(1, (await fixture.Service.GetOverviewAsync()).Configuration.AutoLockMinutes);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(fixture.Session.Current);
    }

    private sealed class FailReadback(IWorkspaceTransactionFactory inner) : IWorkspaceTransactionFactory
    {
        public ValueTask<IWorkspaceReadSnapshot> BeginReadAsync(Guid userId, CancellationToken cancellationToken) =>
            ValueTask.FromException<IWorkspaceReadSnapshot>(new IOException("readback-failure"));

        public ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken) =>
            inner.BeginAsync(cancellationToken);
    }

    [Fact, Trait("Acceptance", "T-SAFE-06")]
    public async Task HistoryPersistenceFailureRollsBackOnlyTheNewOutput()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ConfigureAsync();
        Assert.Equal(AutomaticBackupState.Succeeded, (await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Startup)).State);
        var previous = Assert.Single(Directory.GetFiles(fixture.Output, "*.dankabackup"));
        var bytes = await File.ReadAllBytesAsync(previous);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        fixture.Writer.FailPersistence = true;
        Assert.Equal(AutomaticBackupState.Failed, (await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled)).State);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(previous));
        Assert.Single(Directory.GetFiles(fixture.Output, "*.dankabackup"));
        var manual = Path.Combine(fixture.Output, "manual-failed.dankabackup");
        await Assert.ThrowsAsync<IOException>(() => fixture.Service.BackupAsync(manual).AsTask());
        Assert.False(File.Exists(manual));
        Assert.Empty(Directory.GetFiles(fixture.Output, ".danka-output-*"));
    }

    [Fact]
    public async Task MissingBackupDestinationWarnsBeforeTheNextRunAndReconnectionDoesNotCreateABackup()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ConfigureAsync();
        var first = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Startup);
        Assert.Equal(AutomaticBackupState.Succeeded, first.State);
        var sequence = await fixture.SequenceAsync();
        var disconnected = fixture.Output + "-offline";
        Directory.Move(fixture.Output, disconnected);
        var offline = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled);
        Assert.Equal("BACKUP_DESTINATION_UNAVAILABLE", offline.ErrorCode);
        Assert.Equal(first.LastSuccessfulAtUtc, offline.LastSuccessfulAtUtc);
        Assert.False(Directory.Exists(fixture.Output));
        Directory.Move(disconnected, fixture.Output);
        var reconnected = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled);
        Assert.Equal(AutomaticBackupState.NotDue, reconnected.State);
        Assert.Null(reconnected.ErrorCode);
        Assert.Equal(first.LastSuccessfulAtUtc, reconnected.LastSuccessfulAtUtc);
        Assert.Equal(1, fixture.Writer.BackupCalls);
        Assert.Single((await fixture.Service.GetOverviewAsync()).Runs);
        Assert.Equal(sequence, await fixture.SequenceAsync());

        Directory.Move(fixture.Output, disconnected);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var failed = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled);
        Assert.Equal(AutomaticBackupState.Failed, failed.State);
        Assert.Equal("BACKUP_DESTINATION_UNAVAILABLE", failed.ErrorCode);
        Directory.Move(disconnected, fixture.Output);
        var waiting = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled);
        Assert.Equal(AutomaticBackupState.NotDue, waiting.State);
        Assert.NotNull(waiting.ErrorCode);
        Assert.NotEqual("BACKUP_DESTINATION_UNAVAILABLE", waiting.ErrorCode);
        Assert.Equal(2, fixture.Writer.BackupCalls);
        Assert.Single(Directory.GetFiles(fixture.Output, "*.dankabackup"));
    }

    [Fact, Trait("Acceptance", "T-AUTH-08"), Trait("Acceptance", "T-SAFE-05"), Trait("Acceptance", "T-SAFE-07")]
    public async Task AutomaticBackupRunsWhileLockedAndAsViewerWithoutChangingContentSequence()
    {
        await using var fixture = await Fixture.CreateAsync();
        Assert.Equal(AutomaticBackupState.NotConfigured, (await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Startup)).State);
        await fixture.ConfigureAsync();
        var sequence = await fixture.SequenceAsync();
        fixture.Session.Lock();
        var first = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Startup);
        Assert.Equal(AutomaticBackupState.Succeeded, first.State); Assert.Null(first.ErrorCode);
        Assert.Single(Directory.GetFiles(fixture.Output, "*.dankabackup"));
        Assert.Equal(AutomaticBackupState.NotDue, (await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled)).State);
        Assert.Equal(sequence, await fixture.SequenceAsync());
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        await fixture.Session.SignInAsync("viewer", Fixture.Password);
        var viewerSequence = await fixture.SequenceAsync();
        await Assert.ThrowsAsync<UseCaseException>(() => fixture.Service.BackupAsync(Path.Combine(fixture.Output, "manual.dankabackup")).AsTask());
        var second = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled);
        Assert.Equal(AutomaticBackupState.Succeeded, second.State); Assert.Null(second.ErrorCode);
        Assert.Single(Directory.GetFiles(fixture.Output, "*.dankabackup"));
        Assert.Equal(viewerSequence, await fixture.SequenceAsync());
        await using var transaction = await fixture.Manager.BeginAsync(default);
        var runs = await transaction.Protection.ListRecentRunsAsync(50, default);
        Assert.Equal(2, runs.Count);
        Assert.All(runs, run => { Assert.Equal(MaintenanceStatus.Succeeded, run.Status); Assert.Equal(run.TriggerKind == MaintenanceTrigger.Startup ? sequence : viewerSequence, run.SnapshotSequence); });
        Assert.Single(runs, run => run.OutputReference is null);
        await fixture.Manager.UseWorkspaceAsync(async (workspace, token) =>
        {
            await using var db = workspace.Database.OpenContext();
            var audits = await db.Set<AuditEvent>().Where(row => row.Action.StartsWith("Maintenance.")).ToArrayAsync(token);
            Assert.NotEmpty(audits); Assert.All(audits, row => { Assert.Equal(ActorKind.System, row.ActorKind); Assert.Null(row.ActorUserId); });
            return true;
        }, default);
    }

    [Fact, Trait("Acceptance", "T-SAFE-05"), Trait("Acceptance", "T-SAFE-06")]
    public async Task FailedAutomaticWritePreservesTheLastBackupAndWaitsBeforeRetry()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ConfigureAsync();
        Assert.Equal(AutomaticBackupState.Succeeded, (await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Startup)).State);
        var old = Assert.Single(Directory.GetFiles(fixture.Output, "*.dankabackup"));
        var before = await File.ReadAllBytesAsync(old);
        var sequence = await fixture.SequenceAsync();
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        fixture.Writer.Fail = true;
        var failed = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled);
        Assert.Equal(AutomaticBackupState.Failed, failed.State); Assert.NotNull(failed.LastSuccessfulAtUtc);
        Assert.Equal(before, await File.ReadAllBytesAsync(old));
        Assert.Single(Directory.GetFiles(fixture.Output, "*.dankabackup"));
        var calls = fixture.Writer.BackupCalls;
        var waiting = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled);
        Assert.Equal(AutomaticBackupState.NotDue, waiting.State); Assert.NotNull(waiting.ErrorCode);
        Assert.Equal(calls, fixture.Writer.BackupCalls);
        Assert.Equal(sequence, await fixture.SequenceAsync());
        await using (var transaction = await fixture.Manager.BeginAsync(default))
            Assert.Equal(MaintenanceStatus.Failed, (await transaction.Protection.GetLatestRunAsync(MaintenanceKind.Backup, null, true, default))!.Status);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1)); fixture.Writer.Fail = false;
        Assert.Equal(AutomaticBackupState.Succeeded, (await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Scheduled)).State);
        Assert.False(File.Exists(old)); Assert.Single(Directory.GetFiles(fixture.Output, "*.dankabackup"));
    }

    [Fact]
    public async Task MaintenanceCommitCannotPersistASettingsChangeOrItsAudit()
    {
        await using var fixture = await Fixture.CreateAsync();
        var sequence = await fixture.SequenceAsync();
        await using (var transaction = await fixture.Manager.BeginAsync(default))
        {
            var settings = await transaction.Protection.GetSettingsAsync(default);
            settings.BackupIntervalMinutes = 2;
            Assert.Throws<InvalidOperationException>(() => transaction.CommitMaintenance([new AuditEvent
            {
                Id = Guid.NewGuid(), OperationId = Guid.NewGuid(), ActorKind = ActorKind.System, OccurredAtUtc = fixture.Clock.GetUtcNow(),
                EntityType = nameof(ProtectionSettings), EntityId = settings.Id, Action = "FixtureInvalidCommit", BeforeAfterJson = "{}"
            }], default));
        }
        await using (var transaction = await fixture.Manager.BeginAsync(default))
            Assert.Equal(60, (await transaction.Protection.GetSettingsAsync(default)).BackupIntervalMinutes);
        Assert.Equal(sequence, await fixture.SequenceAsync());
        await fixture.Manager.UseWorkspaceAsync(async (workspace, token) =>
        {
            await using var db = workspace.Database.OpenContext();
            Assert.False(await db.Set<AuditEvent>().AnyAsync(row => row.Action == "FixtureInvalidCommit", token));
            return true;
        }, default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticBackupAllowsConcurrentLockChangesButRejectsAnOutdatedDestination(bool changeDestination)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ConfigureAsync();
        var previous = (await fixture.Service.GetOverviewAsync()).Configuration;
        fixture.Writer.BeforeStage = async () =>
        {
            if (changeDestination)
            {
                var other = new WorkspaceProtectionService(fixture.Manager, fixture.Session, fixture.Writer, fixture.Manager, fixture.Clock);
                await other.SaveConfigurationAsync(new(Guid.NewGuid(), previous.Revision, null, 1, 1, previous.AutoLockMinutes));
            }
            else
            {
                var service = new Application.Settings.DirectorySettingsService(fixture.Manager, fixture.Session, fixture.Clock);
                var settings = await service.GetAsync();
                await service.SaveTempleNameAsync(new(Guid.NewGuid(), settings.ContentChangeSequence, settings.TempleNameRaw, 15));
            }
        };

        var result = await fixture.Service.RunDueBackupAsync(MaintenanceTrigger.Startup);
        var current = (await fixture.Service.GetOverviewAsync()).Configuration;
        Assert.Equal(changeDestination ? AutomaticBackupState.Failed : AutomaticBackupState.Succeeded, result.State);
        Assert.Equal(changeDestination ? previous.AutoLockMinutes : 15, current.AutoLockMinutes);
        Assert.Equal(changeDestination ? null : previous.BackupDirectory, current.BackupDirectory);
        Assert.Equal(changeDestination ? 0 : 1, Directory.GetFiles(fixture.Output, "*.dankabackup").Length);
    }

    private sealed class FaultWriter(IWorkspaceArchiveWriter inner) : IWorkspaceArchiveWriter
    {
        internal bool Fail, FailPersistence;
        internal Func<Task>? BeforeStage;
        internal int BackupCalls;
        public ValueTask<bool> IsBackupDirectoryAvailableAsync(string directory, CancellationToken token) =>
            inner.IsBackupDirectoryAvailableAsync(directory, token);

        public async ValueTask<IStagedWorkspaceArchive> StageBackupAsync(string destination, CancellationToken token)
        {
            BackupCalls++;
            if (BeforeStage is not null) await BeforeStage();
            if (Fail) throw new IOException("fixture-storage-unavailable");
            var staged = await inner.StageBackupAsync(destination, token);
            return FailPersistence ? new FailingPersistence(staged) : staged;
        }
        public ValueTask<IStagedWorkspaceArchive> StagePortableAsync(string destination, string code, CancellationToken token) => inner.StagePortableAsync(destination, code, token);
        public ValueTask<BackupRetentionResult> PruneAutomaticBackupsAsync(string directory, Guid newestRunId, IReadOnlyList<MaintenanceRunDetails> completedRuns,
            int retainedCount, CancellationToken token) => inner.PruneAutomaticBackupsAsync(directory, newestRunId, completedRuns, retainedCount, token);
    }

    private sealed class FailingPersistence(IStagedWorkspaceArchive inner) : IStagedWorkspaceArchive
    {
        public WorkspaceArchiveResult Result => inner.Result;
        public void Complete() => inner.Complete();
        public void Complete(Action persist) => inner.Complete(() => throw new IOException("fixture-history-persistence-failure"));
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class Fixture : IAsyncDisposable
    {
        internal const string Password = "Maintenance-Fixture-Only!";
        private readonly string root = Path.Combine(Path.GetTempPath(), "Danka.NET.Maintenance", Guid.NewGuid().ToString("N"));
        internal string Code { get; private set; } = "";
        internal string Output => Path.Combine(root, "backups");
        internal FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 9, 21, 0, 0, 0, TimeSpan.Zero));
        internal LocalWorkspaceManager Manager { get; }
        internal AuthenticationSession Session { get; }
        internal FaultWriter Writer { get; }
        internal WorkspaceProtectionService Service { get; }
        private Fixture()
        {
            var passwords = new PasswordCredentials();
            Manager = new(new WorkspaceBootstrap(passwords, Clock), passwords, Clock);
            Session = new(Manager, Clock);
            Writer = new(new WorkspaceArchiveWriter(Manager, Clock));
            Service = new(Manager, Session, Writer, Manager, Clock);
        }
        internal static async Task<Fixture> CreateAsync()
        {
            var result = new Fixture();
            try
            {
                var data = Path.Combine(result.root, "workspace"); Directory.CreateDirectory(data); Directory.CreateDirectory(result.Output);
                result.Code = (await result.Manager.CreateAsync(data, new("架空保全寺", true, "admin", "管理者", Password))).RecoveryCode;
                await result.Manager.UseWorkspaceAsync(async (workspace, token) =>
                {
                    await using var db = workspace.Database.OpenContext();
                    var viewer = new AppUser { Id = Guid.NewGuid(), LoginName = "viewer", NormalizedLoginName = "VIEWER", DisplayNameRaw = "閲覧者", Role = UserRole.Viewer, Status = UserStatus.Active, CredentialUpdatedAtUtc = result.Clock.GetUtcNow() };
                    viewer.CredentialHash = new PasswordCredentials().Hash(viewer, Password); db.Add(viewer);
                    (await db.Set<DatasetMetadata>().SingleAsync(token)).ContentChangeSequence++;
                    await db.SaveChangesAsync(token); return true;
                }, default);
                await result.Session.SignInAsync("admin", Password);
                return result;
            }
            catch { await result.DisposeAsync(); throw; }
        }
        internal async Task ConfigureAsync()
        {
            var current = (await Service.GetOverviewAsync()).Configuration;
            await Service.SaveConfigurationAsync(new(Guid.NewGuid(), current.Revision, Output, 1, 1, current.AutoLockMinutes));
        }
        internal async Task<long> SequenceAsync()
        {
            await using var transaction = await Manager.BeginAsync(default);
            return transaction.ContentChangeSequence;
        }
        public async ValueTask DisposeAsync()
        {
            Session.Dispose(); await Manager.DisposeAsync();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
