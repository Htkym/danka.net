using Danka.NET.Application;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class LocalWorkspaceManagerTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Danka.NET.WorkspaceLifetimeTests", Guid.NewGuid().ToString("N"));
    private const string Password = "Runtime-Fixture-Password-Only!";
    public LocalWorkspaceManagerTests() => Directory.CreateDirectory(directory);

    [Fact, Trait("Acceptance", "T-ARC-01"), Trait("Acceptance", "T-AUTH-02")]
    public async Task StandardDiStartsWithoutCreatingDataAndOwnsOneSessionAndWorkspace()
    {
        var registrations = new ServiceCollection().AddDankaApplication().AddDankaLocalWorkspace();
        await using var services = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var lifecycle = services.GetRequiredService<IWorkspaceLifecycle>();
        var session = services.GetRequiredService<IAuthenticationSession>();
        Assert.Same(services.GetRequiredService<AuthenticationSession>(), session);
        Assert.False(lifecycle.IsOpen);
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        Assert.Equal("WORKSPACE_REQUIRED", (await Assert.ThrowsAsync<UseCaseException>(() => session.SignInAsync("admin", Password).AsTask())).Code);
        Assert.Equal("AUTH_REQUIRED", (await Assert.ThrowsAsync<UseCaseException>(() => services.GetRequiredService<HouseholdService>().SearchAsync().AsTask())).Code);
        var created = await lifecycle.CreateAsync(directory, new("架空寺院", true, "admin", "架空管理者", Password));
        Assert.NotEmpty(created.RecoveryCode);
        Assert.True(lifecycle.IsOpen); Assert.True(lifecycle.IsDemo);
        await session.SignInAsync("admin", Password);
        var households = services.GetRequiredService<HouseholdService>();
        await households.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯")));
        Assert.Single(await households.SearchAsync());
        Assert.Same(lifecycle, services.GetRequiredService<IAssetStore>());
        await Assert.ThrowsAsync<UseCaseException>(() => lifecycle.OpenAsync(directory).AsTask());
    }

    [Fact, Trait("Acceptance", "T-ARC-04")]
    public async Task DisposeRejectsNewWorkAndWaitsForTheStartedTransactionBeforeReleasingTheLock()
    {
        var bootstrap = new WorkspaceBootstrap(new PasswordCredentials());
        await using var manager = new LocalWorkspaceManager(bootstrap, new PasswordCredentials());
        await manager.CreateAsync(directory, new("架空寺院", true, "admin", "架空管理者", Password));
        var transaction = await manager.BeginAsync(default);
        var close = manager.DisposeAsync().AsTask();
        Assert.False(close.IsCompleted);
        Assert.False(manager.IsOpen);
        Assert.Equal("WORKSPACE_CLOSING", (await Assert.ThrowsAsync<UseCaseException>(() => manager.BeginAsync(default).AsTask())).Code);
        Assert.Equal("WORKSPACE_IN_USE", (await Assert.ThrowsAsync<UseCaseException>(() => bootstrap.OpenAsync(directory).AsTask())).Code);
        await transaction.DisposeAsync();
        await close.WaitAsync(TimeSpan.FromSeconds(5));
        using var reopened = await bootstrap.OpenAsync(directory);
        Assert.NotEqual(Guid.Empty, reopened.DatasetId);
    }

    [Fact]
    public async Task DeferredReaderDoesNotBlockBackupOrRevocationAndNeverReturnsStaleData()
    {
        var passwords = new PasswordCredentials();
        await using var manager = new LocalWorkspaceManager(new WorkspaceBootstrap(passwords), passwords);
        await manager.CreateAsync(directory, new("架空寺院", true, "admin", "架空管理者", Password));
        using var session = new AuthenticationSession(manager);
        var actor = await session.SignInAsync("admin", Password);
        var executor = new WorkspaceExecutor(manager, session, TimeProvider.System);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = executor.ReadAsync(Permission.Read, async (transaction, token) =>
        {
            entered.SetResult();
            await resume.Task.WaitAsync(token);
            return transaction.ContentChangeSequence;
        }, default);
        await entered.Task;
        try
        {
            await manager.UseWorkspaceAsync(async (workspace, token) =>
            {
                using var snapshot = await WorkspaceSnapshot.CreateAsync(workspace, TimeProvider.System, token);
                using var db = workspace.Database.OpenContext();
                db.Database.SetCommandTimeout(1);
                var user = db.Set<AppUser>().Single(row => row.Id == actor.UserId);
                user.SecurityVersion++;
                db.SaveChanges();
                using var backup = snapshot.Database.OpenContext();
                Assert.Equal(actor.SecurityVersion, backup.Set<AppUser>().Single().SecurityVersion);
                return true;
            }, default);
        }
        finally { resume.SetResult(); }
        Assert.Equal("SESSION_EXPIRED", (await Assert.ThrowsAsync<UseCaseException>(() => reading.AsTask())).Code);
        Assert.Null(session.Current);
        await session.SignInAsync("admin", Password);
        await executor.ReadAsync(Permission.Read, (transaction, _) => ValueTask.FromResult(transaction.ContentChangeSequence), default);
        session.Lock();
        var file = Directory.GetFiles(directory, "dataset.db", SearchOption.AllDirectories).Single();
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    public void Dispose() => Directory.Delete(directory, true);
}
