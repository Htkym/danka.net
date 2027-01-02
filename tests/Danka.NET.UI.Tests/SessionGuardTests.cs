using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class SessionGuardTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateResultIsDisposedEvenWhenProviderIgnoresCancellation(bool lockSession)
    {
        using var session = new AuthenticationSession(new Gateway());
        await session.SignInAsync("editor", "");
        using var lifetime = new CancellationTokenSource();
        var guard = new SessionGuard(session, session.Capture(Permission.Read), lifetime.Token);
        var response = new TaskCompletionSource<MemoryStream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = guard.SendAsync(Permission.EditLedger, _ => new ValueTask<MemoryStream>(response.Task), default);
        if (lockSession)
        {
            session.Lock();
            await session.SignInAsync("editor", "");
        }
        else lifetime.Cancel();
        var data = new MemoryStream();
        response.SetResult(data);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.False(data.CanRead);
    }

    [Fact]
    public void OnlyAnUnchangedRetryReusesTheReceipt()
    {
        var mutation = new PendingOperation();
        var id = mutation.For(("架空", 1));
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(id, mutation.For(("架空", 1)));
        var corrected = mutation.For(("架空家", 1));
        Assert.NotEqual(id, corrected);
        var updated = mutation.For(("架空家", 2));
        Assert.NotEqual(corrected, updated);
        mutation.Clear();
        Assert.NotEqual(updated, mutation.For(("架空家", 2)));
    }

    [Fact]
    public async Task ClosingIsExclusiveAndCannotDismissAReplacementEditor()
    {
        var guard = new Editor();
        var coordinator = new UnsavedChangesCoordinator { Current = guard };
        var close = coordinator.CanLeaveAsync();
        Assert.False(await coordinator.CanLeaveAsync());
        coordinator.Current = new Editor();
        guard.Choice.SetResult(true);
        Assert.False(await close);
    }

    [Fact]
    public async Task ClosingFlushesBeforeConfirmationAndNeverConfirmsAReplacementEditor()
    {
        var response = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = new Editor { Flush = response.Task };
        var coordinator = new UnsavedChangesCoordinator { Current = editor };
        var close = coordinator.CanLeaveAsync();
        Assert.False(editor.Prompted);
        coordinator.Current = new Editor();
        response.SetResult(true);
        Assert.False(await close);
        Assert.False(editor.Prompted);
    }

    [Fact]
    public async Task AManualLockConfirmsBusyDraftsAndDoesNotLockAReplacementEditor()
    {
        var editor = new Editor { Busy = true, HasUnsavedInput = true };
        var coordinator = new UnsavedChangesCoordinator { Current = editor };
        Assert.False(await coordinator.CanLockAsync(() => Task.FromResult(false)));
        var locking = coordinator.CanLockAsync(() => editor.Choice.Task);
        coordinator.Current = new Editor { Busy = true };
        editor.Choice.SetResult(true);
        Assert.False(await locking);
        Assert.True(await coordinator.CanLockAsync(() => throw new NotSupportedException()));
    }

    private sealed class Editor : IWorkspaceGuard
    {
        public TaskCompletionSource<bool> Choice { get; } = new();
        public bool Busy { get; init; }
        public bool HasUnsavedInput { get; init; }
        public Task<bool> Flush { get; init; } = Task.FromResult(true);
        public bool Prompted { get; private set; }
        public Task<bool> FlushAutoSaveAsync() => Flush;
        public Task<bool> CanLeaveAsync() { Prompted = true; return Choice.Task; }
        public void Save() => throw new NotSupportedException();
        public void Escape() => throw new NotSupportedException();
    }

    private sealed class Gateway : IAuthenticationGateway
    {
        private readonly UserAccess user = new(Guid.NewGuid(), "入力", UserRole.Editor, UserStatus.Active, 1);
        public ValueTask<UserAccess?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken) => new(user);
        public ValueTask<UserAccess?> AuthenticateAutomaticallyAsync(CancellationToken cancellationToken) => new(user);
    }
}
