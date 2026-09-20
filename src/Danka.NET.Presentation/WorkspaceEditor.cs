using System.Runtime.ExceptionServices;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Security;
using Zen.Mvvm;

namespace Danka.NET.Presentation;

/// <summary>A registered business editor. The containing workspace owns selection and account changes.</summary>
[ViewModel]
public abstract partial class WorkspaceEditor : Screen
{
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanReadChanged = new(nameof(CanRead));
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanWriteChanged = new(nameof(CanWrite));
    private readonly IDispatcher dispatcher;
    private readonly SemaphoreSlim gate = new(1, 1);
    private ActivationScope? activation;
    private Guid ownerId;

    protected WorkspaceEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction)
    {
        Application = application; Session = session; this.dispatcher = dispatcher; Interaction = interaction;
        ErrorText = StatusText = string.Empty;
    }

    protected IZendiator Application { get; }
    protected IAuthenticationSession Session { get; }
    protected IWorkspaceInteraction Interaction { get; }
    public abstract string Title { get; }
    public abstract bool HasDraft { get; }
    protected virtual Permission WritePermission => Permission.EditLedger;
    [Observable] public partial bool IsBusy { get; private set; }
    [Observable, Notify(nameof(HasError))] public partial string ErrorText { get; protected set; }
    [Observable] public partial string StatusText { get; protected set; }
    public bool HasError => ErrorText.Length != 0;
    public bool CanRead => activation is { Token.IsCancellationRequested: false } && !IsBusy && Session.Current is not null;
    public bool CanWrite => CanRead && Session.Current is { } user && (ownerId == Guid.Empty || ownerId == user.UserId)
        && RolePermissions.Allows(user.Role, WritePermission);

    [Command(CanExecute = nameof(CanRead))]
    public Task RefreshAsync(CancellationToken cancellationToken = default) => RunAsync(Permission.Read, RefreshCoreAsync, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    public Task SaveAsync(CancellationToken cancellationToken = default) => RunAsync(WritePermission, SaveCoreAsync, cancellationToken);

    protected abstract Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken);
    protected abstract Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken);
    protected abstract void ClearDraft();
    protected abstract void ClearPrivateLists();

    public void Reset()
    {
        ClearDraft(); ClearPrivateLists(); ownerId = Guid.Empty; ErrorText = StatusText = string.Empty;
        NotifyCommands();
    }

    public void RecordActivity() => Session.RecordActivity();

    protected Task RunAsync(Permission permission, Func<SessionLease, CancellationToken, Task> action, CancellationToken cancellationToken = default)
    {
        var lease = Session.Capture(permission);
        EnsureOwner(lease);
        return TrackAsync(async token =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lease.CancellationToken);
            Session.EnsureCurrent(lease);
            await action(lease, linked.Token);
        }, cancellationToken);
    }

    /// <summary>Apply awaited results only while the original actor and screen activation are still current.</summary>
    protected void Apply(SessionLease lease, Action update)
    {
        if (activation is null || activation.Token.IsCancellationRequested) throw new OperationCanceledException();
        Session.EnsureCurrent(lease);
        update();
    }

    public override async ValueTask<bool> CanLeaveAsync(CancellationToken cancellationToken = default)
    {
        var accepted = false;
        await TrackAsync(async token =>
        {
            if (!HasDraft) { accepted = true; return; }
            var lease = Session.Current?.UserId == ownerId ? Session.Capture(Permission.Read) : null;
            var canSave = lease is not null && RolePermissions.Allows(lease.User.Role, WritePermission);
            var choice = await Interaction.ConfirmUnsavedAsync(canSave, token);
            token.ThrowIfCancellationRequested();
            if (lease is not null) Session.EnsureCurrent(lease);
            if (choice == UnsavedDecision.Discard) { Reset(); accepted = true; }
            else if (choice == UnsavedDecision.Save && canSave)
            {
                var writeLease = Session.Capture(WritePermission);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, writeLease.CancellationToken);
                await SaveCoreAsync(writeLease, linked.Token);
                linked.Token.ThrowIfCancellationRequested();
                Session.EnsureCurrent(writeLease);
                accepted = true;
            }
        }, cancellationToken);
        return accepted;
    }

    protected override ValueTask OnActivatedAsync(ActivationScope scope, CancellationToken cancellationToken)
    {
        activation = scope;
        if (Session.Current is not null) EnsureOwner(Session.Capture(Permission.Read));
        else ClearPrivateLists();
        EventHandler changed = (_, _) => dispatcher.Post(() =>
        {
            if (!ReferenceEquals(activation, scope) || scope.Token.IsCancellationRequested) return;
            if (Session.Current is not { } user || user.UserId != ownerId) ClearPrivateLists();
            NotifyCommands();
        });
        Session.Changed += changed;
        scope.Add(Disposable.Create(() => Session.Changed -= changed));
        NotifyCommands();
        return ValueTask.CompletedTask;
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        activation = null; IsBusy = false; NotifyCommands();
        return ValueTask.CompletedTask;
    }

    private void EnsureOwner(SessionLease lease)
    {
        if (ownerId != Guid.Empty && ownerId != lease.User.UserId)
        {
            if (HasDraft) throw new UseCaseException("DRAFT_OWNER_CHANGED", "別の利用者の未保存入力があります。利用者を切り替える前に処理してください。");
            Reset();
        }
        ownerId = lease.User.UserId;
    }

    private async Task TrackAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        var scope = activation ?? throw new InvalidOperationException("The editor is inactive.");
        ExceptionDispatchInfo? failure = null;
        await scope.Run(async lifetimeToken =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken, cancellationToken);
            var entered = false;
            try
            {
                await gate.WaitAsync(linked.Token); entered = true;
                IsBusy = true; ErrorText = string.Empty; NotifyCommands();
                await action(linked.Token);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                if (ReferenceEquals(activation, scope) && !scope.Token.IsCancellationRequested)
                    ErrorText = error is UseCaseException useCase ? useCase.Message : "処理を完了できませんでした。入力を保持したまま、もう一度お試しください。";
                failure = ExceptionDispatchInfo.Capture(error);
            }
            finally
            {
                if (entered)
                {
                    if (ReferenceEquals(activation, scope)) { IsBusy = false; NotifyCommands(); }
                    gate.Release();
                }
            }
        });
        failure?.Throw();
    }

    protected virtual void NotifyCommands()
    {
        OnPropertyChanged(CanReadChanged); OnPropertyChanged(CanWriteChanged);
        RefreshCommand.NotifyCanExecuteChanged(); SaveCommand.NotifyCanExecuteChanged();
    }
}
