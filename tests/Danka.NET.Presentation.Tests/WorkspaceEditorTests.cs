using Danka.NET.Application;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure;
using Danka.NET.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Zen.Mvvm;

namespace Danka.NET.Tests;

public sealed class WorkspaceEditorTests
{
    [Fact]
    public async Task LateResultCannotReplaceDraftAfterLockAndDeactivationWaitsForActualCompletion()
    {
        var session = new AuthenticationSession(new Gateway());
        using (session)
        await using (var services = new ServiceCollection().AddDankaApplication().AddDankaLocalWorkspace().BuildServiceProvider())
        await using (var scope = services.CreateAsyncScope())
        {
            await session.SignInAsync("fixture", "fixture");
            await using var editor = new Editor(scope.ServiceProvider.GetRequiredService<IZendiator>(), session);
            var availableStates = new List<bool>();
            editor.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(editor.CanWrite)) availableStates.Add(editor.CanWrite); };
            await editor.ActivateAsync();
            Assert.Contains(true, availableStates);
            Assert.True(editor.CanRead); Assert.True(editor.CanWrite);
            var refresh = editor.RefreshCommand.ExecuteAsync();
            await editor.Started.Task;
            session.Lock();
            Assert.Contains(false, availableStates);
            var deactivation = editor.DeactivateAsync();
            Assert.False(deactivation.IsCompleted);
            editor.Finished.SetResult();
            await deactivation;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
            Assert.Equal("未保存の原文", editor.Draft); Assert.Equal(0, editor.AppliedResults);
            await session.SignInAsync("fixture", "fixture");
            await editor.ActivateAsync();
            await editor.RefreshCommand.ExecuteAsync();
            Assert.Equal(1, editor.AppliedResults); Assert.True(editor.HasDraft);
            session.Lock(); await session.SignInAsync("other", "fixture");
            Assert.False(editor.CanWrite);
            var commandStates = new List<bool>();
            editor.SaveCommand.CanExecuteChanged += (_, _) => commandStates.Add(editor.SaveCommand.CanExecute(null));
            editor.Reset();
            Assert.True(editor.CanWrite); Assert.Contains(true, commandStates);
        }
    }

    private sealed class Editor(IZendiator application, IAuthenticationSession session) : WorkspaceEditor(application, session, new Dispatcher(), new Interaction())
    {
        internal TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string Draft = "未保存の原文";
        internal int AppliedResults;
        public override string Title => "試験";
        public override bool HasDraft => Draft.Length != 0;
        protected override async Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
        {
            Started.TrySetResult(); await Finished.Task; // Simulates I/O that did not honor cancellation.
            Apply(lease, () => AppliedResults++);
        }
        protected override Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken) => Task.CompletedTask;
        protected override void ClearDraft() => Draft = string.Empty;
        protected override void ClearPrivateLists() { }
    }
    private sealed class Dispatcher : IDispatcher { public void Post(Action action) => action(); }
    private sealed class Gateway : IAuthenticationGateway
    {
        private readonly Guid id = Guid.NewGuid();
        private readonly Guid otherId = Guid.NewGuid();
        public ValueTask<UserAccess?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken) => new(new UserAccess(loginName == "other" ? otherId : id, "架空利用者", UserRole.Editor, UserStatus.Active, 1));
        public ValueTask<UserAccess?> AuthenticateAutomaticallyAsync(CancellationToken cancellationToken) => new((UserAccess?)null);
    }
    private sealed class Interaction : IWorkspaceInteraction
    {
        public ValueTask<string?> ChooseArchiveAsync(CancellationToken cancellationToken) => new((string?)null);
        public ValueTask<string?> ChooseDirectoryAsync(CancellationToken cancellationToken) => new((string?)null);
        public ValueTask<UnsavedDecision> ConfirmUnsavedAsync(bool canSave, CancellationToken cancellationToken) => new(UnsavedDecision.Cancel);
        public ValueTask<bool> ConfirmAsync(string title, string message, CancellationToken cancellationToken) => new(false);
        public ValueTask<bool> ShowRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken) => new(false);
    }
}
