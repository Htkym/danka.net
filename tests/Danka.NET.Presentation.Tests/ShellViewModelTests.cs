using Danka.NET.Application;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Infrastructure;
using Danka.NET.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Zendiator;
using Zen.Mvvm;

namespace Danka.NET.Tests;

public sealed class ShellViewModelTests
{
    [Fact]
    public async Task GeneratedCommandUsesApplicationAndFailsClosedUntilProtectionIsImplemented()
    {
        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        var vm = scope.ServiceProvider.GetRequiredService<ShellViewModel>();
        await vm.ActivateAsync();
        var states = new List<string>();
        using var subscription = vm.ObserveStatusText().Subscribe(states.Add);
        await vm.RefreshCommand.ExecuteAsync();
        Assert.False(vm.CanUseBusinessFeatures);
        Assert.Contains("保護・復旧", vm.StatusText);
        Assert.Equal(2, states.Count);
        Assert.False(vm.RefreshCommand.IsRunning);
    }

    [Fact]
    public async Task FailureDoesNotShowSuccessAndCanRetry()
    {
        var handler = new ControlledHandler { Failure = new IOException("test failure") };
        await using var services = CreateServices(handler);
        await using var scope = services.CreateAsyncScope();
        var vm = scope.ServiceProvider.GetRequiredService<ShellViewModel>();
        await vm.ActivateAsync();
        var previous = vm.StatusText;
        await Assert.ThrowsAsync<IOException>(() => vm.RefreshCommand.ExecuteAsync());
        Assert.Equal(previous, vm.StatusText);
        Assert.False(vm.CanUseBusinessFeatures);
        Assert.NotEmpty(vm.ErrorText);
        Assert.DoesNotContain("test failure", vm.ErrorText);
        handler.Failure = null;
        await vm.RefreshCommand.ExecuteAsync();
        Assert.Empty(vm.ErrorText);
        Assert.Equal("確認済み", vm.StatusText);
    }

    [Fact]
    public async Task RunningRequestIsNotRepeatedAndCancellationIsObserved()
    {
        var handler = new ControlledHandler { Wait = true };
        await using var services = CreateServices(handler);
        await using var scope = services.CreateAsyncScope();
        var vm = scope.ServiceProvider.GetRequiredService<ShellViewModel>();
        await vm.ActivateAsync();
        var first = vm.RefreshCommand.ExecuteAsync();
        Assert.Same(first, vm.RefreshCommand.ExecuteAsync());
        Assert.Equal(1, handler.Calls);
        vm.RefreshCommand.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(vm.CanUseBusinessFeatures);
        Assert.Contains("取り消し", vm.StatusText);
    }

    [Fact]
    public async Task DeactivationCancelsTrackedRequestAndReactivationAllowsRefresh()
    {
        var handler = new ControlledHandler { Wait = true };
        await using var services = CreateServices(handler);
        await using var scope = services.CreateAsyncScope();
        var vm = scope.ServiceProvider.GetRequiredService<ShellViewModel>();
        Assert.False(vm.RefreshCommand.CanExecute(null));
        await vm.ActivateAsync();
        var request = vm.RefreshCommand.ExecuteAsync();
        await vm.DeactivateAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.False(vm.RefreshCommand.IsRunning);
        Assert.False(vm.RefreshCommand.CanExecute(null));
        handler.Wait = false;
        await vm.ActivateAsync();
        await vm.RefreshCommand.ExecuteAsync();
        Assert.Equal(2, handler.Calls);
        Assert.Equal("確認済み", vm.StatusText);
    }

    private static ServiceProvider CreateServices(ControlledHandler? handler = null)
    {
        var services = new ServiceCollection();
        if (handler is not null) services.AddSingleton<IZendiator>(handler);
        services.AddDankaApplication();
        services.AddDankaLocalWorkspace();
        services.AddTransient<ShellViewModel>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private sealed class ControlledHandler : IZendiator
    {
        public ValueTask<HouseholdSaveResult> SendAsync(SaveHousehold request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<HouseholdSaveResult> SendAsync(SetHouseholdDeleted request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<IReadOnlyList<HouseholdDetails>> SendAsync(GetHouseholds request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<WorkspaceCreationResult> SendAsync(CreateWorkspace request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<Unit> SendAsync(OpenWorkspace request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<UserAccess> SendAsync(SignIn request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Exception? Failure { get; set; }
        public bool Wait { get; set; }
        public int Calls { get; private set; }
        public async ValueTask<WorkspaceStatus> SendAsync(GetWorkspaceStatus request, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Wait) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            if (Failure is not null) throw Failure;
            return new(false, "確認済み");
        }
    }
}
