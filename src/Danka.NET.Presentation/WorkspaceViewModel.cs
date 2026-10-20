using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using Danka.NET.Application;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Presentation.Burial;
using Danka.NET.Presentation.Maps;
using Zen.Mvvm;

namespace Danka.NET.Presentation;

[ViewModel]
public sealed partial class WorkspaceViewModel : Screen
{
    private static readonly PropertyChangedEventArgs SkipSignInChanged = new(nameof(SkipSignIn));
    private readonly IZendiator _application;
    private readonly IAuthenticationSession _session;
    private readonly IWorkspaceLifecycle _lifecycle;
    private readonly IDispatcher _dispatcher;
    private readonly IWorkspaceInteraction _interaction;
    private readonly IAppPreferences _preferences;
    private ActivationScope? _activation;
    private Guid _draftId;
    private long _draftRevision;
    private Guid? _districtId, _categoryId, _representativePersonId;
    private Guid _draftOwnerId;
    private Guid _viewOwnerId;
    private SaveHousehold? _pendingSave;
    private SetHouseholdDeleted? _pendingDeletion;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private bool _signInTransition;
    private string? _pendingRecoveryCode;

    public WorkspaceViewModel(IZendiator application, IAuthenticationSession session, IWorkspaceLifecycle lifecycle,
        IDispatcher dispatcher, IWorkspaceInteraction interaction, IEnumerable<WorkspaceEditor>? editors = null, IAppPreferences? preferences = null)
    {
        _application = application;
        _session = session;
        _lifecycle = lifecycle;
        _dispatcher = dispatcher;
        _interaction = interaction;
        _preferences = preferences ?? new TransientPreferences();
        LastWorkspaceDirectory = _preferences.LastWorkspaceDirectory ?? string.Empty;
        SignedInUserName = string.Empty;
        Tabs = [new("世帯", null), .. (editors ?? []).Select(editor => new WorkspaceTab(editor.Title, editor))];
        foreach (var burial in Tabs.Select(tab => tab.Editor).OfType<BurialEditor>())
            burial.NavigateToPublishedMapAsync = OpenPublishedMapTargetAsync;
        foreach (var map in Tabs.Select(tab => tab.Editor).OfType<MapEditor>())
            map.NavigateToBurialSpaceAsync = OpenMapBurialSpaceAsync;
        SelectedTab = Tabs[0];
        Households = [];
        WorkspaceDirectory = string.Empty;
        TempleName = string.Empty;
        AdministratorLogin = string.Empty;
        AdministratorName = string.Empty;
        SetupPassword = string.Empty;
        SetupPasswordConfirmation = string.Empty;
        RestoreArchivePath = string.Empty;
        RestoreRecoveryCode = string.Empty;
        RestoreAdministratorLogin = string.Empty;
        RestoreAdministratorPassword = string.Empty;
        RestoreAdministratorPasswordConfirmation = string.Empty;
        RestoreReason = string.Empty;
        RestoreExistingAdministratorLogin = string.Empty;
        RestoreExistingAdministratorPassword = string.Empty;
        LoginName = string.Empty;
        LoginPassword = string.Empty;
        HouseholdName = string.Empty;
        HouseholdReading = string.Empty;
        HouseholdPostalCode = string.Empty;
        HouseholdAddress = string.Empty;
        HouseholdPhone = string.Empty;
        HouseholdNote = string.Empty;
        HouseholdReason = string.Empty;
        StatusText = "保存先フォルダーを選び、新規作成または開く操作をしてください。";
        ErrorText = string.Empty;
    }

    public ObservableCollection<HouseholdDetails> Households { get; }
    public IReadOnlyList<WorkspaceTab> Tabs { get; }
    [Observable, Notify(nameof(ActiveEditor))] public partial WorkspaceTab SelectedTab { get; private set; }
    public WorkspaceEditor? ActiveEditor => SelectedTab.Editor;

    [Observable] public partial string WorkspaceDirectory { get; set; }
    [Observable] public partial string TempleName { get; set; }
    [Observable] public partial string AdministratorLogin { get; set; }
    [Observable] public partial string AdministratorName { get; set; }
    [Observable] public partial string SetupPassword { get; set; }
    [Observable] public partial string SetupPasswordConfirmation { get; set; }
    [Observable] public partial bool IsDemo { get; set; }
    [Observable] public partial string LoginName { get; set; }
    [Observable] public partial string LoginPassword { get; set; }
    [Observable] public partial string HouseholdName { get; set; }
    [Observable] public partial string HouseholdReading { get; set; }
    [Observable] public partial string HouseholdPostalCode { get; set; }
    [Observable] public partial string HouseholdAddress { get; set; }
    [Observable] public partial string HouseholdPhone { get; set; }
    [Observable] public partial string HouseholdNote { get; set; }
    [Observable] public partial string HouseholdReason { get; set; }
    [Observable] public partial string SearchText { get; set; }
    [Observable] public partial bool IsBusy { get; private set; }
    [Observable] public partial bool HasPendingRecoveryCode { get; private set; }
    [Observable] public partial bool NeedsUpgrade { get; private set; }
    [Observable] public partial bool IsWorkspaceOpen { get; private set; }
    [Observable] public partial bool IsSignedIn { get; private set; }
    [Observable] public partial bool IsSignInVisible { get; private set; }
    [Observable] public partial bool IsTrashVisible { get; private set; }
    [Observable] public partial bool IsEditing { get; private set; }
    [Observable] public partial bool IsAdministrator { get; private set; }
    [Observable] public partial bool IsApplyingHouseholds { get; private set; }
    [Observable] public partial HouseholdDetails? SelectedHousehold { get; private set; }
    [Observable] public partial string StatusText { get; private set; }
    [Observable, Notify(nameof(HasError))] public partial string ErrorText { get; private set; }
    [Observable, Notify(nameof(HasLastWorkspace))] public partial string LastWorkspaceDirectory { get; private set; }
    [Observable] public partial string SignedInUserName { get; private set; }
    [Observable] public partial UserRole SignedInRole { get; private set; }

    public bool IsPrivateVisible => IsWorkspaceOpen && IsSignedIn;
    public bool IsSetupVisible => !IsWorkspaceOpen;
    public bool HasError => !string.IsNullOrEmpty(ErrorText);
    public bool HasLastWorkspace => LastWorkspaceDirectory.Length != 0;
    public bool HasDraft => ActiveEditor?.HasDraft ?? (IsEditing && HasDraftContent());
    public bool CanUseCommands => _activation is { Token.IsCancellationRequested: false };
    private bool CanSignInWithoutPassword => CanUseCommands && SkipSignIn;

    public bool SkipSignIn
    {
        get => _preferences.SkipSignIn;
        set
        {
            if (_preferences.SkipSignIn == value) return;
            if (!value || _session.Current is { Role: UserRole.Administrator }) _preferences.SkipSignIn = value;
            OnPropertyChanged(SkipSignInChanged);
            SignInWithoutPasswordCommand.NotifyCanExecuteChanged();
        }
    }

    protected override async ValueTask OnActivatedAsync(ActivationScope scope, CancellationToken cancellationToken)
    {
        _activation = scope;
        IsWorkspaceOpen = _lifecycle.IsOpen;
        UpdateVisibility();
        EventHandler changed = OnSessionChanged;
        _session.Changed += changed;
        scope.Add(Disposable.Create(() => _session.Changed -= changed));
        scope.Add(Disposable.Create(CancelCommands));
        RefreshSessionState();
        NotifyCommands();
        if (ActiveEditor is { } editor && _session.Current is not null) await editor.ActivateAsync();
    }

    protected override async ValueTask OnDeactivatedAsync()
    {
        _activation = null;
        ClearRestoreSecrets();
        LoginPassword = SetupPassword = SetupPasswordConfirmation = string.Empty;
        CancelCommands();
        NotifyCommands();
        if (ActiveEditor is { } editor) await editor.DeactivateAsync();
    }

    public override async ValueTask<bool> CanLeaveAsync(CancellationToken cancellationToken = default)
    {
        var accepted = false;
        await RunAsync(async token =>
        {
            if (HasPendingRecoveryCode) await ShowRecoveryCodeCoreAsync(token);
            accepted = !HasDraft || await ResolveUnsavedAsync(token);
        }, cancellationToken);
        return accepted;
    }

    public void RecordActivity()
    {
        if (IsPrivateVisible) _session.RecordActivity();
    }

    public async Task<bool> SelectTabAsync(WorkspaceTab? tab, CancellationToken cancellationToken = default)
    {
        if (tab is null || !Tabs.Contains(tab)) return false;
        if (tab == SelectedTab) return true;
        var lease = _session.Capture(Permission.Read);
        var accepted = false;
        await RunAsync(async token =>
        {
            _session.EnsureCurrent(lease);
            if (!await ResolveUnsavedAsync(token)) return;
            var previous = ActiveEditor;
            try
            {
                if (tab.Editor is { } next)
                {
                    await next.ActivateAsync();
                    await next.RefreshAsync(token);
                }
                else
                {
                    var selectedId = SelectedHousehold?.Id;
                    await LoadHouseholdsCoreAsync(token);
                    LoadDraft(Households.FirstOrDefault(value => value.Id == selectedId));
                    await ReadRepresentativePeopleAsync(lease, replace: true, token);
                    await ReadHouseholdRelationsAsync(lease, token);
                }
                _session.EnsureCurrent(lease);
                if (previous is not null) await previous.DeactivateAsync();
                _session.EnsureCurrent(lease);
                SelectedTab = tab;
                accepted = true;
            }
            catch
            {
                if (tab.Editor is not null) await tab.Editor.DeactivateAsync();
                if (previous is not null && _session.Current?.UserId == lease.User.UserId) await previous.ActivateAsync();
                throw;
            }
        }, cancellationToken);
        return accepted;
    }

    private async Task<bool> OpenPublishedMapTargetAsync(Guid burialSpaceId, PublishedMapTarget target, CancellationToken cancellationToken)
    {
        var tab = Tabs.SingleOrDefault(value => value.Editor is MapEditor);
        if (tab?.Editor is not MapEditor map || ActiveEditor is not BurialEditor burial || burial.SelectedSpace?.Id != burialSpaceId)
            return false;
        var lease = _session.Capture(Permission.Read);
        var accepted = false;
        await RunAsync(async token =>
        {
            _session.EnsureCurrent(lease);
            await map.ActivateAsync();
            try
            {
                var prepared = await map.PreparePublishedTargetAsync(burialSpaceId, target, token);
                if (!await ResolveUnsavedAsync(token)) return;
                if (!await map.OpenPreparedPublishedTargetAsync(prepared, token)) return;
                _session.EnsureCurrent(lease);
                await burial.DeactivateAsync();
                SelectedTab = tab;
                accepted = true;
            }
            finally
            {
                if (!accepted) await map.DeactivateAsync();
            }
        }, cancellationToken);
        return accepted;
    }

    public async Task<bool> SelectHouseholdAsync(HouseholdDetails? household, CancellationToken cancellationToken = default)
    {
        if (!IsPrivateVisible) return false;
        var lease = _session.Capture(Permission.Read);
        var accepted = false;
        await RunAsync(async token =>
        {
            _session.EnsureCurrent(lease);
            if (household == SelectedHousehold) { accepted = true; return; }
            if (!await ResolveUnsavedAsync(token)) return;
            _session.EnsureCurrent(lease);
            LoadDraft(household);
            await ReadRepresentativePeopleAsync(lease, replace: true, token);
            await ReadHouseholdRelationsAsync(lease, token);
            accepted = true;
        }, cancellationToken);
        return accepted;
    }

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task ChooseDirectoryAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        var directory = await _interaction.ChooseDirectoryAsync(token);
        token.ThrowIfCancellationRequested();
        if (directory is not null) WorkspaceDirectory = directory;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task CreateWorkspaceAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        try
        {
        if (string.IsNullOrWhiteSpace(WorkspaceDirectory)) throw new UseCaseException("VALIDATION_FAILED", "保存先フォルダーを選択してください。");
        if (SetupPassword != SetupPasswordConfirmation) throw new UseCaseException("VALIDATION_FAILED", "確認用パスワードが一致しません。");
        ClearError();
        var result = await _application.SendAsync(new CreateWorkspace(WorkspaceDirectory,
            new WorkspaceSetup(TempleName, IsDemo, AdministratorLogin, AdministratorName, SetupPassword)), token);
        // Creation has committed. Retain the only recovery-code copy until the user acknowledges it.
        _pendingRecoveryCode = result.RecoveryCode;
        HasPendingRecoveryCode = true;
        IsWorkspaceOpen = _lifecycle.IsOpen;
        UpdateVisibility();
        StatusText = "保存先を作成しました。管理者としてログインしてください。";
        LoginName = AdministratorLogin;
        RememberWorkspace();
        SetupPassword = SetupPasswordConfirmation = string.Empty;
        await ShowRecoveryCodeCoreAsync(token);
        await SignInIfSkippedAsync(token);
        }
        finally { SetupPassword = SetupPasswordConfirmation = string.Empty; }
    }, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task ShowRecoveryCodeAsync(CancellationToken cancellationToken) => RunAsync(ShowRecoveryCodeCoreAsync, cancellationToken);

    private async Task ShowRecoveryCodeCoreAsync(CancellationToken token)
    {
        if (_pendingRecoveryCode is not { } code) return;
        if (!await _interaction.ShowRecoveryCodeAsync(code, token))
            throw new UseCaseException("RECOVERY_CODE_PENDING", "回復コードの記録がまだ済んでいません。「回復コードを記録する」から確認できます。");
        _pendingRecoveryCode = null;
        HasPendingRecoveryCode = false;
    }

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task OpenWorkspaceAsync(CancellationToken cancellationToken) => RunAsync(OpenWorkspaceCoreAsync, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task OpenLastWorkspaceAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        if (!HasLastWorkspace) throw new UseCaseException("VALIDATION_FAILED", "前回の保存先がありません。保存先フォルダーを選択してください。");
        WorkspaceDirectory = LastWorkspaceDirectory;
        await OpenWorkspaceCoreAsync(token);
    }, cancellationToken);

    private async Task OpenWorkspaceCoreAsync(CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(WorkspaceDirectory)) throw new UseCaseException("VALIDATION_FAILED", "保存先フォルダーを選択してください。");
        ClearError();
        try { await _application.SendAsync(new OpenWorkspace(WorkspaceDirectory), token); }
        catch (UseCaseException error) when (error.Code == "WORKSPACE_UPGRADE_REQUIRED") { NeedsUpgrade = true; throw; }
        IsWorkspaceOpen = _lifecycle.IsOpen;
        NeedsUpgrade = false;
        UpdateVisibility();
        StatusText = "保存先を開きました。ログインしてください。";
        RememberWorkspace();
        await SignInIfSkippedAsync(token);
    }

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task UpgradeWorkspaceAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        try
        {
        if (!await _interaction.ConfirmAsync("保存形式を更新しますか。", "元の世代を残し、別の世代で更新と整合性確認を行います。管理者の利用者名とパスワードを入力してから進めてください。", token)) return;
        await _application.SendAsync(new UpgradeWorkspace(WorkspaceDirectory, AdministratorLogin, SetupPassword), token);
        IsWorkspaceOpen = _lifecycle.IsOpen;
        NeedsUpgrade = false;
        UpdateVisibility();
        StatusText = "保存形式を更新しました。以前の世代も保存先に残っています。ログインしてください。";
        RememberWorkspace();
        SetupPassword = SetupPasswordConfirmation = string.Empty;
        await SignInIfSkippedAsync(token);
        }
        finally { SetupPassword = SetupPasswordConfirmation = string.Empty; }
    }, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task SignInAsync(CancellationToken cancellationToken) =>
        RunAsync(token => SignInCoreAsync(value => _application.SendAsync(new SignIn(LoginName, LoginPassword), value), token), cancellationToken);

    [Command(CanExecute = nameof(CanSignInWithoutPassword))]
    private Task SignInWithoutPasswordAsync(CancellationToken cancellationToken) => RunAsync(token => SignInCoreAsync(SignInAutomaticallyAsync, token), cancellationToken);

    private ValueTask<UserAccess> SignInAutomaticallyAsync(CancellationToken token) => _application.SendAsync(new SignInAutomatically(), token);

    private async Task SignInIfSkippedAsync(CancellationToken token)
    {
        if (!SkipSignIn || !IsSignInVisible) return;
        try { await SignInCoreAsync(SignInAutomaticallyAsync, token); }
        catch (UseCaseException error) { ErrorText = error.Message; }
    }

    private void RememberWorkspace()
    {
        _preferences.LastWorkspaceDirectory = WorkspaceDirectory;
        LastWorkspaceDirectory = WorkspaceDirectory;
    }

    private async Task SignInCoreAsync(Func<CancellationToken, ValueTask<UserAccess>> authenticate, CancellationToken token)
    {
        _signInTransition = true;
        try
        {
        if (_session.Current is not null)
        {
            if (!await ResolveUnsavedAsync(token)) return;
            _session.Lock();
        }
        ClearError();
        var user = await authenticate(token);
        LoginPassword = string.Empty;
        token.ThrowIfCancellationRequested();
        if (_session.Current?.UserId != user.UserId) return;
        var lease = _session.Capture(Permission.Read);
        if (_viewOwnerId != Guid.Empty && _viewOwnerId != user.UserId)
        {
            if (HasDraft && !await _interaction.ConfirmAsync("入力内容を破棄しますか。", "別の利用者の未保存入力があります。続けると破棄されます。", token))
            {
                _session.Lock();
                return;
            }
            _session.EnsureCurrent(lease);
            DiscardDraft();
            foreach (var tab in Tabs) tab.Editor?.Reset();
            SearchText = string.Empty;
            SelectDistrictFilter(null); SelectCategoryFilter(null);
            IsTrashVisible = false;
        }
        _session.EnsureCurrent(lease);
        ShowSignedInUser(user);
        if (ActiveEditor is { } editor)
        {
            await editor.ActivateAsync();
            await editor.RefreshAsync(token);
        }
        else
        {
            await LoadHouseholdsCoreAsync(token);
            await ReadRepresentativePeopleAsync(lease, replace: true, token);
            await ReadHouseholdRelationsAsync(lease, token);
        }
        }
        finally { LoginPassword = string.Empty; _signInTransition = false; }
    }

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task GetHouseholdsAsync(CancellationToken cancellationToken) => RunAsync(LoadHouseholdsCoreAsync, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task ToggleTrashAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        if (!await ResolveUnsavedAsync(token)) return;
        IsTrashVisible = !IsTrashVisible;
        await LoadHouseholdsCoreAsync(token);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task NewHouseholdAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        if (!await ResolveUnsavedAsync(token)) return;
        LoadDraft(null);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task CancelEditAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        var previous = SelectedHousehold;
        if (!await ResolveUnsavedAsync(token)) return;
        LoadDraft(SelectedHousehold ?? previous);
        var lease = _session.Capture(Permission.Read);
        await ReadRepresentativePeopleAsync(lease, replace: true, token);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task SaveHouseholdAsync(CancellationToken cancellationToken) => RunAsync(SaveHouseholdCoreAsync, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task SetHouseholdDeletedAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        var household = SelectedHousehold ?? throw new UseCaseException("VALIDATION_FAILED", "対象の世帯を選択してください。");
        if (!IsAdministrator) throw new UseCaseException("ACCESS_DENIED", "この操作を実行する権限がありません。");
        if (string.IsNullOrWhiteSpace(HouseholdReason)) throw new UseCaseException("VALIDATION_FAILED", "削除・復元理由を入力してください。");
        var action = household.IsDeleted ? "復元" : "削除";
        if (!await _interaction.ConfirmAsync($"世帯を{action}", $"「{household.Input.DisplayNameRaw}」を{action}します。", token)) return;
        var request = GetDeleteRequest(household);
        ClearError();
        var lease = _session.Capture(Permission.DeleteOrRestore);
        var result = await _application.SendAsync(request, token);
        _session.EnsureCurrent(lease);
        _ = result;
        await LoadHouseholdsCoreAsync(token);
        _session.EnsureCurrent(lease);
        LoadDraft(null);
        StatusText = $"世帯を{action}しました。";
    }, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task LockAsync(CancellationToken cancellationToken) => (_activation ?? throw new InvalidOperationException("The screen is inactive.")).Run(token =>
    {
        token.ThrowIfCancellationRequested();
        _session.Lock();
        return Task.CompletedTask;
    });

    private async Task SaveHouseholdCoreAsync(CancellationToken token)
    {
        if (!IsEditing) throw new UseCaseException("VALIDATION_FAILED", "新規登録または編集する世帯を選択してください。");
        var input = DraftInput();
        var request = GetSaveRequest(input);
        ClearError();
        var lease = _session.Capture(Permission.EditLedger);
        var result = await _application.SendAsync(request, token);
        _session.EnsureCurrent(lease);
        await LoadHouseholdsCoreAsync(token);
        _session.EnsureCurrent(lease);
        // Keep the submitted operation unchanged until the refresh succeeds. A retry then replays its receipt.
        // The committed record may no longer match the active filter or the displayed page.
        LoadDraft(new HouseholdDetails(result.HouseholdId, result.Revision, request.Input, false, null));
        await ReadRepresentativePeopleAsync(lease, replace: true, token);
        await ReadHouseholdRelationsAsync(lease, token);
        StatusText = "世帯を保存しました。";
    }

    private async Task LoadHouseholdsCoreAsync(CancellationToken token)
    {
        var lease = _session.Capture(IsTrashVisible ? Permission.DeleteOrRestore : Permission.Read);
        ClearError();
        var values = await _application.SendAsync(new GetHouseholds(SearchText, districtFilterId, categoryFilterId, IsTrashVisible, Take: 100), token);
        token.ThrowIfCancellationRequested();
        _session.EnsureCurrent(lease);
        if (_viewOwnerId != Guid.Empty && _viewOwnerId != lease.User.UserId) return;
        IsApplyingHouseholds = true;
        try
        {
            Households.Clear();
            foreach (var value in values) Households.Add(value);
        }
        finally { IsApplyingHouseholds = false; }
        StatusText = values.Count == 100 ? "世帯を100件まで表示しています。検索条件を指定してください。" : $"世帯を{values.Count}件表示しています。";
        await ReadHouseholdOptionsAsync(lease, token);
    }

    private async Task<bool> ResolveUnsavedAsync(CancellationToken token)
    {
        if (ActiveEditor is not null) return await ActiveEditor.CanLeaveAsync(token);
        if (!HasDraft) return true;
        var lease = _session.Current is null ? null : _session.Capture(Permission.Read);
        var decision = await _interaction.ConfirmUnsavedAsync(CanSave, token);
        token.ThrowIfCancellationRequested();
        if (lease is not null) _session.EnsureCurrent(lease);
        switch (decision)
        {
            case UnsavedDecision.Save:
                await SaveHouseholdCoreAsync(token);
                return true;
            case UnsavedDecision.Discard:
                DiscardDraft();
                return true;
            default:
                return false;
        }
    }

    private bool CanSave
    {
        get
        {
            var user = _session.Current;
            return IsEditing && user?.UserId == _draftOwnerId && user is not null && RolePermissions.Allows(user.Role, Permission.EditLedger)
                && !string.IsNullOrWhiteSpace(HouseholdName);
        }
    }

    private void LoadDraft(HouseholdDetails? household)
    {
        if (SelectedHousehold?.Id != household?.Id) ClearHouseholdRelations();
        SelectedHousehold = household;
        _draftId = household?.Id ?? Guid.NewGuid();
        _draftRevision = household?.Revision ?? 0;
        _districtId = household?.Input.DistrictId;
        _categoryId = household?.Input.CategoryId;
        _representativePersonId = household?.Input.RepresentativePersonId;
        HouseholdName = household?.Input.DisplayNameRaw ?? string.Empty;
        HouseholdReading = household?.Input.ReadingRaw ?? string.Empty;
        HouseholdPostalCode = household?.Input.PostalCodeRaw ?? string.Empty;
        HouseholdAddress = household?.Input.AddressRaw ?? string.Empty;
        HouseholdPhone = household?.Input.PhoneRaw ?? string.Empty;
        HouseholdNote = household?.Input.NoteRaw ?? string.Empty;
        HouseholdReason = string.Empty;
        _draftOwnerId = _session.Current?.UserId ?? Guid.Empty;
        _pendingSave = null;
        _pendingDeletion = null;
        IsEditing = household is not null || IsPrivateVisible;
        LoadHouseholdDraftOptions();
    }

    private HouseholdInput DraftInput() => new(HouseholdName, EmptyToNull(HouseholdReading), EmptyToNull(HouseholdPostalCode),
        EmptyToNull(HouseholdAddress), EmptyToNull(HouseholdPhone), _districtId, _categoryId, _representativePersonId, EmptyToNull(HouseholdNote));

    private bool HasDraftContent()
    {
        var selected = SelectedHousehold;
        if (selected is null) return !string.IsNullOrEmpty(HouseholdName) || !string.IsNullOrEmpty(HouseholdReading)
            || !string.IsNullOrEmpty(HouseholdPostalCode) || !string.IsNullOrEmpty(HouseholdAddress)
            || !string.IsNullOrEmpty(HouseholdPhone) || !string.IsNullOrEmpty(HouseholdNote)
            || _districtId is not null || _categoryId is not null || _representativePersonId is not null;
        return DraftInput() != selected.Input || !string.IsNullOrEmpty(HouseholdReason);
    }

    private SaveHousehold GetSaveRequest(HouseholdInput input)
    {
        if (_pendingSave is { } request && request.HouseholdId == _draftId && request.ExpectedRevision == _draftRevision
            && request.Input == input && request.Reason == HouseholdReason) return request;
        return _pendingSave = new SaveHousehold(Guid.NewGuid(), _draftId, _draftRevision, input, HouseholdReason);
    }

    private SetHouseholdDeleted GetDeleteRequest(HouseholdDetails household)
    {
        if (_pendingDeletion is { } request && request.HouseholdId == household.Id && request.ExpectedRevision == household.Revision
            && request.Deleted == !household.IsDeleted && request.Reason == HouseholdReason) return request;
        return _pendingDeletion = new SetHouseholdDeleted(Guid.NewGuid(), household.Id, household.Revision, !household.IsDeleted, HouseholdReason);
    }
    private static string? EmptyToNull(string value) => value.Length == 0 ? null : value;

    private async Task RunAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        var scope = _activation ?? throw new InvalidOperationException("The screen is inactive.");
        ExceptionDispatchInfo? failure = null;
        await scope.Run(async lifetimeToken =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken, cancellationToken);
            var entered = false;
            try
            {
                await _operationGate.WaitAsync(linked.Token);
                entered = true;
                IsBusy = true;
                await action(linked.Token);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested) { throw; }
            catch (UseCaseException error) { ErrorText = error.Message; failure = ExceptionDispatchInfo.Capture(error); }
            catch (Exception error) { ErrorText = "処理に失敗しました。入力を確認して、もう一度お試しください。"; failure = ExceptionDispatchInfo.Capture(error); }
            finally { if (entered) { IsBusy = false; _operationGate.Release(); } }
        });
        failure?.Throw();
    }

    private void OnSessionChanged(object? sender, EventArgs args)
    {
        try { _dispatcher.Post(RefreshSessionState); }
        catch { /* The departing UI must not throw from a session timer callback. */ }
    }

    private void RefreshSessionState()
    {
        var user = _session.Current;
        if (user is null)
        {
            if (!_signInTransition) CancelCommands();
            HideSignedInUser();
            UpdateVisibility();
            ClearHouseholds();
            StatusText = IsWorkspaceOpen ? "ログインしてください。" : StatusText;
            return;
        }
        if (_signInTransition) return;
        // A session notification never opens private data. The sign-in command does that after it verifies the lease.
        if (!IsSignedIn || _viewOwnerId != user.UserId)
        {
            CancelCommands();
            HideSignedInUser();
            UpdateVisibility();
            ClearHouseholds();
        }
    }

    private void HideSignedInUser()
    {
        IsSignedIn = false;
        IsAdministrator = false;
        SignedInUserName = string.Empty;
    }

    private void ShowSignedInUser(UserAccess user)
    {
        IsSignedIn = true;
        IsAdministrator = user.Role == UserRole.Administrator;
        SignedInUserName = user.DisplayName;
        SignedInRole = user.Role;
        UpdateVisibility();
        _draftOwnerId = user.UserId;
        _viewOwnerId = user.UserId;
        StatusText = $"{user.DisplayName}としてログインしました。";
    }

    private void DiscardDraft()
    {
        ClearHouseholdRelations();
        SelectedHousehold = null;
        _draftId = Guid.Empty;
        _draftRevision = 0;
        _districtId = _categoryId = _representativePersonId = null;
        HouseholdName = HouseholdReading = HouseholdPostalCode = HouseholdAddress = HouseholdPhone = HouseholdNote = HouseholdReason = string.Empty;
        _draftOwnerId = Guid.Empty;
        _pendingSave = null;
        _pendingDeletion = null;
        IsEditing = false;
        LoadHouseholdDraftOptions();
    }

    private void ClearError() => ErrorText = string.Empty;
    private void UpdateVisibility() => IsSignInVisible = IsWorkspaceOpen && !IsSignedIn;
    private void ClearHouseholds()
    {
        IsApplyingHouseholds = true;
        try { Households.Clear(); }
        finally { IsApplyingHouseholds = false; }
        ClearHouseholdOptionsForLock();
        ClearHouseholdRelations();
    }
    private void CancelCommands()
    {
        ChooseDirectoryCommand.Cancel(); CreateWorkspaceCommand.Cancel(); OpenWorkspaceCommand.Cancel(); SignInCommand.Cancel();
        OpenLastWorkspaceCommand.Cancel(); SignInWithoutPasswordCommand.Cancel();
        ShowRecoveryCodeCommand.Cancel();
        UpgradeWorkspaceCommand.Cancel();
        ChooseRestoreArchiveCommand.Cancel(); RestoreWorkspaceCommand.Cancel();
        GetHouseholdsCommand.Cancel(); ToggleTrashCommand.Cancel(); NewHouseholdCommand.Cancel(); CancelEditCommand.Cancel();
        SaveHouseholdCommand.Cancel(); SetHouseholdDeletedCommand.Cancel(); LockCommand.Cancel();
        RefreshHouseholdOptionsCommand.Cancel(); LoadMoreRepresentativePeopleCommand.Cancel();
    }
    private void NotifyCommands()
    {
        ChooseDirectoryCommand.NotifyCanExecuteChanged(); CreateWorkspaceCommand.NotifyCanExecuteChanged(); OpenWorkspaceCommand.NotifyCanExecuteChanged();
        OpenLastWorkspaceCommand.NotifyCanExecuteChanged(); SignInWithoutPasswordCommand.NotifyCanExecuteChanged();
        ShowRecoveryCodeCommand.NotifyCanExecuteChanged();
        UpgradeWorkspaceCommand.NotifyCanExecuteChanged();
        ChooseRestoreArchiveCommand.NotifyCanExecuteChanged(); RestoreWorkspaceCommand.NotifyCanExecuteChanged();
        SignInCommand.NotifyCanExecuteChanged(); GetHouseholdsCommand.NotifyCanExecuteChanged(); ToggleTrashCommand.NotifyCanExecuteChanged();
        NewHouseholdCommand.NotifyCanExecuteChanged(); CancelEditCommand.NotifyCanExecuteChanged(); SaveHouseholdCommand.NotifyCanExecuteChanged();
        SetHouseholdDeletedCommand.NotifyCanExecuteChanged(); LockCommand.NotifyCanExecuteChanged();
        RefreshHouseholdOptionsCommand.NotifyCanExecuteChanged(); LoadMoreRepresentativePeopleCommand.NotifyCanExecuteChanged();
    }

    private sealed class TransientPreferences : IAppPreferences
    {
        public bool SkipSignIn { get; set; }
        public string? LastWorkspaceDirectory { get; set; }
    }
}
