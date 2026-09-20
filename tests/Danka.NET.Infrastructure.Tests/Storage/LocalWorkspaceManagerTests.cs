using Danka.NET.Application;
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

    public void Dispose() => Directory.Delete(directory, true);
}
