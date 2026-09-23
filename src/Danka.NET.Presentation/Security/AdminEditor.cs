using System.Collections.ObjectModel;
using System.ComponentModel;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Security;

[ViewModel]
public sealed partial class AdminEditor : WorkspaceEditor
{
    private static readonly PropertyChangedEventArgs HasDraftChanged = new(nameof(HasDraft));
    private static readonly PropertyChangedEventArgs CanManageUsersChanged = new(nameof(CanManageUsers));
    private static readonly PropertyChangedEventArgs CanSaveUserChanged = new(nameof(CanSaveUser));
    private static readonly PropertyChangedEventArgs CanLoadMoreAuditChanged = new(nameof(CanLoadMoreAudit));
    private static readonly PropertyChangedEventArgs IsAdministratorChanged = new(nameof(IsAdministrator));
    private AppUserDetails? baseline;
    private Guid draftId;
    private Guid listOwnerId;
    private bool applyingUserSelection;
    private bool hasMoreAudit;
    private PendingUserSave? pendingSave;
    private static readonly PropertyChangedEventArgs HasPendingUserSaveChanged = new(nameof(HasPendingUserSave));

    private sealed record PendingUserSave(Guid OperationId, Guid Id, long ExpectedRevision, string LoginName, string DisplayName,
        UserRole Role, UserStatus Status, bool HasPassword, string Reason);

    public AdminEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction)
        : base(application, session, dispatcher, interaction)
    {
        Users = [];
        AuditEvents = [];
        LoginName = DisplayName = Password = Reason = string.Empty;
        Role = UserRole.Viewer;
        Status = UserStatus.Active;
    }

    public override string Title => "利用者と監査";
    protected override Permission WritePermission => Permission.ManageUsers;
    public ObservableCollection<AppUserDetails> Users { get; }
    public ObservableCollection<AuditEventDetails> AuditEvents { get; }
    public bool IsAdministrator => Session.Current is { Role: UserRole.Administrator };
    public bool CanManageUsers => CanRead && IsAdministrator;
    public bool CanSaveUser => CanManageUsers && draftId != Guid.Empty;
    public bool CanLoadMoreAudit => CanManageUsers && hasMoreAudit;
    public bool HasPendingUserSave => pendingSave is not null;
    public bool IsApplyingUserSelection => applyingUserSelection;
    public override bool HasDraft => draftId != Guid.Empty && (pendingSave is not null || (baseline is null
        ? !string.IsNullOrEmpty(LoginName) || !string.IsNullOrEmpty(DisplayName) || !string.IsNullOrEmpty(Password) || !string.IsNullOrEmpty(Reason)
        : LoginName != baseline.LoginName || DisplayName != baseline.DisplayName || Role != baseline.Role
            || Status != baseline.Status || !string.IsNullOrEmpty(Password) || !string.IsNullOrEmpty(Reason)));

    [Observable, Notify(nameof(HasDraft))] public partial string LoginName { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string DisplayName { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial UserRole Role { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial UserStatus Status { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Password { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Reason { get; set; }
    [Observable] public partial AppUserDetails? SelectedUser { get; private set; }
    [Observable, Notify(nameof(CanSaveUser))] public partial bool IsEditingUser { get; private set; }

    protected override async Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (lease.User.Role != UserRole.Administrator)
        {
            Apply(lease, () =>
            {
                ClearAdminState();
                StatusText = "利用者と監査履歴は管理者だけが確認できます。";
            });
            return;
        }
        var users = await Application.SendAsync(new GetAppUsers(), cancellationToken);
        var audit = await Application.SendAsync(new GetAuditEvents(), cancellationToken);
        Apply(lease, () =>
        {
            var selectedId = SelectedUser?.Id;
            var preserveDraft = HasDraft;
            ReplaceUsers(users);
            ReplaceAudit(audit, append: false);
            listOwnerId = lease.User.UserId;
            if (!preserveDraft) LoadUser(users.FirstOrDefault(user => user.Id == selectedId));
            StatusText = preserveDraft ? "未保存の利用者入力を保持しています。" : "利用者と監査履歴を更新しました。";
        });
    }

    protected override async Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        try
        {
            var request = CreateSaveRequest();
            AppUserDetails saved;
            try { saved = await Application.SendAsync(request, cancellationToken); }
            catch (UseCaseException error) when (error.Code is "PASSWORD_POLICY" or "LOGIN_CONFLICT" or "LAST_ADMINISTRATOR" or "VALIDATION_FAILED")
            {
                pendingSave = null;
                OnPropertyChanged(HasPendingUserSaveChanged);
                NotifyDraft();
                throw;
            }
            if (lease.CancellationToken.IsCancellationRequested)
            {
                // Only a confirmed change to this actor may update the locked screen.
                if (saved.Id == lease.User.UserId && saved.SecurityVersion != lease.User.SecurityVersion && Session.Current is null)
                {
                    LoadUser(saved);
                    StatusText = "利用者を保存しました。変更後の情報でログインし直してください。";
                }
                return;
            }
            var users = await Application.SendAsync(new GetAppUsers(), cancellationToken);
            var audit = await Application.SendAsync(new GetAuditEvents(), cancellationToken);
            Apply(lease, () =>
            {
                ReplaceUsers(users);
                ReplaceAudit(audit, append: false);
                listOwnerId = lease.User.UserId;
                LoadUser(users.FirstOrDefault(user => user.Id == saved.Id) ?? saved);
                StatusText = "利用者を保存しました。";
            });
        }
        finally
        {
            // Do not retain a credential for a retry, including when a write committed but the reply failed.
            if (MayClearPassword(lease)) Password = string.Empty;
        }
    }

    private bool MayClearPassword(SessionLease lease)
    {
        if (Session.Current is null) return true;
        try { return Session.Capture(Permission.Read).SessionId == lease.SessionId; }
        catch (UseCaseException) { return false; }
    }

    [Command(CanExecute = nameof(CanManageUsers))]
    private async Task NewUserAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(Permission.ManageUsers, (lease, _) =>
        {
            Apply(lease, () =>
            {
                LoadUser(null);
                draftId = Guid.NewGuid();
                IsEditingUser = true;
                StatusText = "新しい利用者の情報と初期パスワードを入力してください。";
                NotifyDraft();
            });
            return Task.CompletedTask;
        }, cancellationToken);
    }

    public async Task<bool> SelectUserAsync(AppUserDetails? user, CancellationToken cancellationToken = default)
    {
        if (user is null && baseline is null && draftId != Guid.Empty) return true;
        if (user?.Id == SelectedUser?.Id && (user is not null || draftId == Guid.Empty)) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.ManageUsers, (lease, _) =>
        {
            Apply(lease, () => LoadUser(user));
            return Task.CompletedTask;
        }, cancellationToken);
        return true;
    }

    [Command(CanExecute = nameof(CanLoadMoreAudit))]
    private Task LoadMoreAuditAsync(CancellationToken cancellationToken) => RunAsync(Permission.ReadAudit, async (lease, token) =>
    {
        if (AuditEvents.Count == 0) return;
        var page = await Application.SendAsync(new GetAuditEvents(AuditEvents[^1].Sequence), token);
        Apply(lease, () => ReplaceAudit(page, append: true));
    }, cancellationToken);

    [Command(CanExecute = nameof(CanManageUsers))]
    private async Task ReloadAfterDiscardingDraftAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RefreshAsync(cancellationToken);
    }

    protected override void ClearDraft() => LoadUser(baseline);

    protected override void ClearPrivateLists()
    {
        Password = string.Empty;
        ReplaceUsers([]);
        AuditEvents.Clear();
        hasMoreAudit = false;
        OnPropertyChanged(CanLoadMoreAuditChanged);
        LoadMoreAuditCommand.NotifyCanExecuteChanged();
    }

    protected override ValueTask OnActivatedAsync(ActivationScope scope, CancellationToken cancellationToken)
    {
        if (Session.Current is { } user && (user.Role != UserRole.Administrator || listOwnerId != Guid.Empty && listOwnerId != user.UserId))
            ClearAdminState();
        return base.OnActivatedAsync(scope, cancellationToken);
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        Password = string.Empty;
        return base.OnDeactivatedAsync();
    }

    protected override void NotifyCommands()
    {
        base.NotifyCommands();
        OnPropertyChanged(CanManageUsersChanged);
        OnPropertyChanged(CanSaveUserChanged);
        OnPropertyChanged(CanLoadMoreAuditChanged);
        OnPropertyChanged(IsAdministratorChanged);
        NewUserCommand.NotifyCanExecuteChanged();
        LoadMoreAuditCommand.NotifyCanExecuteChanged();
        ReloadAfterDiscardingDraftCommand.NotifyCanExecuteChanged();
    }

    private SaveAppUser CreateSaveRequest()
    {
        if (draftId == Guid.Empty) throw new UseCaseException("USER_REQUIRED", "利用者を選択してください。");
        if (string.IsNullOrWhiteSpace(Reason)) throw new UseCaseException("VALIDATION_FAILED", "変更理由を入力してください。");
        if (pendingSave?.HasPassword == true && string.IsNullOrEmpty(Password))
            throw new UseCaseException("USER_SAVE_CONFIRMATION_REQUIRED", "前と同じパスワードを再入力して保存結果を確認してください。");
        if (baseline is null && string.IsNullOrEmpty(Password))
            throw new UseCaseException("PASSWORD_POLICY", "新しい利用者には初期パスワードを入力してください。");
        var candidate = new PendingUserSave(Guid.NewGuid(), draftId, baseline?.Revision ?? 0, LoginName, DisplayName,
            Role, Status, !string.IsNullOrEmpty(Password), Reason);
        if (pendingSave is { } pending)
        {
            if (candidate with { OperationId = pending.OperationId } != pending)
                throw new UseCaseException("USER_SAVE_CONFIRMATION_REQUIRED", "保存結果を確認中です。同じ内容とパスワードを再入力して保存するか、入力を破棄して更新してください。");
            candidate = pending;
        }
        else
        {
            pendingSave = candidate;
            OnPropertyChanged(HasPendingUserSaveChanged);
            NotifyDraft();
        }
        return new SaveAppUser(candidate.OperationId, candidate.Id, candidate.ExpectedRevision, candidate.LoginName, candidate.DisplayName,
            candidate.Role, candidate.Status, candidate.HasPassword ? Password : null, candidate.Reason);
    }

    private void LoadUser(AppUserDetails? user)
    {
        applyingUserSelection = true;
        try
        {
            baseline = user;
            pendingSave = null;
            OnPropertyChanged(HasPendingUserSaveChanged);
            draftId = user?.Id ?? Guid.Empty;
            SelectedUser = user;
            LoginName = user?.LoginName ?? string.Empty;
            DisplayName = user?.DisplayName ?? string.Empty;
            Role = user?.Role ?? UserRole.Viewer;
            Status = user?.Status ?? UserStatus.Active;
            Password = Reason = string.Empty;
            IsEditingUser = user is not null;
            NotifyDraft();
        }
        finally { applyingUserSelection = false; }
    }

    private void ReplaceUsers(IReadOnlyList<AppUserDetails> users)
    {
        applyingUserSelection = true;
        try
        {
            Users.Clear();
            foreach (var user in users) Users.Add(user);
        }
        finally { applyingUserSelection = false; }
    }

    private void ReplaceAudit(IReadOnlyList<AuditEventDetails> page, bool append)
    {
        if (!append) AuditEvents.Clear();
        foreach (var item in page) AuditEvents.Add(item);
        hasMoreAudit = page.Count == 50;
        OnPropertyChanged(CanLoadMoreAuditChanged);
        LoadMoreAuditCommand.NotifyCanExecuteChanged();
    }

    private void ClearAdminState()
    {
        baseline = null;
        pendingSave = null;
        OnPropertyChanged(HasPendingUserSaveChanged);
        draftId = Guid.Empty;
        listOwnerId = Guid.Empty;
        LoadUser(null);
        ReplaceUsers([]);
        AuditEvents.Clear();
        hasMoreAudit = false;
        OnPropertyChanged(CanLoadMoreAuditChanged);
        LoadMoreAuditCommand.NotifyCanExecuteChanged();
    }

    private void NotifyDraft()
    {
        OnPropertyChanged(HasDraftChanged);
        OnPropertyChanged(CanSaveUserChanged);
    }
}
