using System.Collections.ObjectModel;
using System.ComponentModel;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Security;
using Danka.NET.Application.Settings;
using Danka.NET.Domain.Records;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Settings;

[ViewModel]
public sealed partial class DirectorySettingsEditor : WorkspaceEditor
{
    private static readonly PropertyChangedEventArgs HasDraftChanged = new(nameof(HasDraft));
    private static readonly PropertyChangedEventArgs CanManageDirectoryChanged = new(nameof(CanManageDirectory));
    private static readonly PropertyChangedEventArgs CanSaveDirectoryChanged = new(nameof(CanSaveDirectory));
    private static readonly PropertyChangedEventArgs IsDirectoryAdministratorChanged = new(nameof(IsDirectoryAdministrator));
    private DirectorySettings? settings;
    private LookupOption? lookupBaseline;
    private SaveTempleName? pendingTempleName;
    private SaveHouseholdLookup? pendingLookup;
    private Guid settingsOwnerId;
    private Guid lookupDraftId;
    private bool applyingLookupSelection;

    public DirectorySettingsEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction)
        : base(application, session, dispatcher, interaction)
    {
        Lookups = [];
        TempleName = LookupCode = LookupLabel = LookupReason = string.Empty;
        LookupKind = LookupKind.District;
        LookupSortOrder = 0;
        LookupIsActive = true;
    }

    public override string Title => "台帳の設定";
    protected override Permission WritePermission => Permission.ManageSettings;
    public ObservableCollection<LookupOption> Lookups { get; }
    public bool IsDirectoryAdministrator => Session.Current is { Role: UserRole.Administrator };
    public bool CanManageDirectory => CanRead && IsDirectoryAdministrator;
    public bool CanSaveDirectory => CanManageDirectory && settings is not null && (IsEditingTemple || IsEditingLookup);
    public bool IsApplyingLookupSelection => applyingLookupSelection;
    public override bool HasDraft => settings is not null && (pendingTempleName is not null || pendingLookup is not null
        || IsEditingTemple && (TempleName != settings.TempleNameRaw || !string.IsNullOrWhiteSpace(LookupReason))
        || IsEditingLookup && (lookupBaseline is null || LookupCode != lookupBaseline.Code || LookupLabel != lookupBaseline.LabelRaw
            || LookupSortOrder != lookupBaseline.SortOrder || LookupIsActive != lookupBaseline.IsActive || !string.IsNullOrWhiteSpace(LookupReason)));

    [Observable, Notify(nameof(HasDraft))] public partial string TempleName { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string LookupCode { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string LookupLabel { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial int LookupSortOrder { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial bool LookupIsActive { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string LookupReason { get; set; }
    [Observable] public partial LookupKind LookupKind { get; private set; }
    [Observable] public partial LookupOption? SelectedLookup { get; private set; }
    [Observable, Notify(nameof(HasDraft)), Notify(nameof(CanSaveDirectory))] public partial bool IsEditingTemple { get; private set; }
    [Observable, Notify(nameof(HasDraft)), Notify(nameof(CanSaveDirectory))] public partial bool IsEditingLookup { get; private set; }

    protected override async Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (lease.User.Role != UserRole.Administrator)
        {
            Apply(lease, () =>
            {
                ClearDirectoryState();
                StatusText = "寺院名、地区、区分の設定は管理者が行います。";
            });
            return;
        }
        var current = await Application.SendAsync(new GetDirectorySettings(), cancellationToken);
        Apply(lease, () =>
        {
            if (HasDraft)
            {
                ReplaceLookups(current.Lookups);
                StatusText = "未保存の設定入力を保持しています。";
                return;
            }
            LoadSettings(current, lease.User.UserId);
            StatusText = "寺院名、地区、区分を確認できます。";
        });
    }

    protected override async Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (IsEditingTemple)
        {
            var retrying = pendingTempleName is not null;
            var request = GetTempleRequest();
            try { await Application.SendAsync(request, cancellationToken); }
            catch (UseCaseException) { if (!retrying) ClearFailedTempleSave(request); throw; }
            var current = await Application.SendAsync(new GetDirectorySettings(), cancellationToken);
            Apply(lease, () =>
            {
                LoadSettings(current, lease.User.UserId);
                StatusText = "寺院名を保存しました。";
            });
            return;
        }
        if (IsEditingLookup)
        {
            var retrying = pendingLookup is not null;
            var request = GetLookupRequest();
            try { await Application.SendAsync(request, cancellationToken); }
            catch (UseCaseException) { if (!retrying) ClearFailedLookupSave(request); throw; }
            var current = await Application.SendAsync(new GetDirectorySettings(), cancellationToken);
            Apply(lease, () =>
            {
                LoadSettings(current, lease.User.UserId);
                StatusText = "地区・区分を保存しました。";
            });
            return;
        }
        throw new UseCaseException("VALIDATION_FAILED", "保存する寺院名または地区・区分を選択してください。");
    }

    [Command(CanExecute = nameof(CanManageDirectory))]
    private async Task BeginTempleEditAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(Permission.ManageSettings, (lease, _) =>
        {
            Apply(lease, () =>
            {
                if (settings is null) throw new UseCaseException("SETTINGS_REQUIRED", "設定を読み込んでから編集してください。");
                ClearEditingState();
                TempleName = settings.TempleNameRaw;
                IsEditingTemple = true;
                StatusText = "寺院名を編集しています。変更理由を入力して保存してください。";
            });
            return Task.CompletedTask;
        }, cancellationToken);
    }

    public async Task<bool> SelectLookupAsync(LookupOption? lookup, CancellationToken cancellationToken = default)
    {
        if (settings is null) return false;
        if (lookup?.Id == SelectedLookup?.Id) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.ManageSettings, (lease, _) =>
        {
            Apply(lease, () => LoadLookup(lookup));
            return Task.CompletedTask;
        }, cancellationToken);
        return true;
    }

    [Command(CanExecute = nameof(CanManageDirectory))]
    private Task NewDistrictAsync(CancellationToken cancellationToken) => NewLookupAsync(LookupKind.District, cancellationToken);

    [Command(CanExecute = nameof(CanManageDirectory))]
    private Task NewHouseholdCategoryAsync(CancellationToken cancellationToken) => NewLookupAsync(LookupKind.HouseholdCategory, cancellationToken);

    [Command(CanExecute = nameof(CanManageDirectory))]
    private async Task ReloadDirectorySettingsAfterDiscardingDraftAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RefreshAsync(cancellationToken);
    }

    protected override void ClearDraft()
    {
        ClearEditingState();
        TempleName = settings?.TempleNameRaw ?? string.Empty;
        OnPropertyChanged(HasDraftChanged);
        OnPropertyChanged(CanSaveDirectoryChanged);
    }

    protected override void ClearPrivateLists()
    {
        if (Session.Current is { } user && settingsOwnerId != Guid.Empty && settingsOwnerId != user.UserId)
            ClearDirectoryState();
    }

    protected override ValueTask OnActivatedAsync(ActivationScope scope, CancellationToken cancellationToken)
    {
        if (Session.Current is { } user && settingsOwnerId != Guid.Empty && settingsOwnerId != user.UserId)
            ClearDirectoryState();
        return base.OnActivatedAsync(scope, cancellationToken);
    }

    protected override void NotifyCommands()
    {
        base.NotifyCommands();
        OnPropertyChanged(CanManageDirectoryChanged);
        OnPropertyChanged(CanSaveDirectoryChanged);
        OnPropertyChanged(IsDirectoryAdministratorChanged);
        BeginTempleEditCommand.NotifyCanExecuteChanged();
        NewDistrictCommand.NotifyCanExecuteChanged();
        NewHouseholdCategoryCommand.NotifyCanExecuteChanged();
        ReloadDirectorySettingsAfterDiscardingDraftCommand.NotifyCanExecuteChanged();
    }

    private async Task NewLookupAsync(LookupKind kind, CancellationToken cancellationToken)
    {
        if (settings is null) throw new UseCaseException("SETTINGS_REQUIRED", "設定を読み込んでから編集してください。");
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(Permission.ManageSettings, (lease, _) =>
        {
            Apply(lease, () =>
            {
                ClearEditingState();
                SelectedLookup = null;
                lookupDraftId = Guid.NewGuid();
                LookupKind = kind;
                LookupCode = LookupLabel = LookupReason = string.Empty;
                LookupSortOrder = 0;
                LookupIsActive = true;
                IsEditingLookup = true;
                StatusText = kind == LookupKind.District ? "新しい地区を入力しています。" : "新しい区分を入力しています。";
            });
            return Task.CompletedTask;
        }, cancellationToken);
    }

    private SaveTempleName GetTempleRequest()
    {
        var current = settings ?? throw new UseCaseException("SETTINGS_REQUIRED", "設定を読み込んでから保存してください。");
        if (string.IsNullOrWhiteSpace(LookupReason)) throw new UseCaseException("VALIDATION_FAILED", "変更理由を入力してください。");
        if (pendingTempleName is { } request)
        {
            if (request.ExpectedContentSequence == current.ContentChangeSequence && request.TempleNameRaw == TempleName && request.Reason == LookupReason) return request;
            throw new UseCaseException("SAVE_CONFIRMATION_REQUIRED", "前の保存結果を確認中です。入力を変更せず保存を再試行するか、入力を破棄して更新してください。");
        }
        pendingTempleName = new(Guid.NewGuid(), current.ContentChangeSequence, TempleName, LookupReason);
        OnPropertyChanged(HasDraftChanged);
        return pendingTempleName;
    }

    private SaveHouseholdLookup GetLookupRequest()
    {
        if (string.IsNullOrWhiteSpace(LookupReason)) throw new UseCaseException("VALIDATION_FAILED", "変更理由を入力してください。");
        var baseline = lookupBaseline;
        if (pendingLookup is { } request)
        {
            if (request.Id == lookupDraftId && request.ExpectedRevision == (baseline?.Revision ?? 0) && request.Kind == LookupKind
                && request.Code == LookupCode && request.LabelRaw == LookupLabel && request.SortOrder == LookupSortOrder && request.IsActive == LookupIsActive && request.Reason == LookupReason) return request;
            throw new UseCaseException("SAVE_CONFIRMATION_REQUIRED", "前の保存結果を確認中です。入力を変更せず保存を再試行するか、入力を破棄して更新してください。");
        }
        pendingLookup = new(Guid.NewGuid(), lookupDraftId, baseline?.Revision ?? 0, LookupKind, LookupCode, LookupLabel, LookupSortOrder, LookupIsActive, LookupReason);
        OnPropertyChanged(HasDraftChanged);
        return pendingLookup;
    }

    private void ClearFailedTempleSave(SaveTempleName request)
    {
        if (pendingTempleName != request) return;
        pendingTempleName = null;
        OnPropertyChanged(HasDraftChanged);
    }

    private void ClearFailedLookupSave(SaveHouseholdLookup request)
    {
        if (pendingLookup != request) return;
        pendingLookup = null;
        OnPropertyChanged(HasDraftChanged);
    }

    private void LoadSettings(DirectorySettings value, Guid ownerId)
    {
        settings = value;
        settingsOwnerId = ownerId;
        ReplaceLookups(value.Lookups);
        ClearEditingState();
        TempleName = value.TempleNameRaw;
        StatusText = string.Empty;
        OnPropertyChanged(HasDraftChanged);
        OnPropertyChanged(CanSaveDirectoryChanged);
    }

    private void LoadLookup(LookupOption? value)
    {
        ClearEditingState();
        SelectedLookup = value;
        if (value is null)
        {
            TempleName = settings?.TempleNameRaw ?? string.Empty;
            return;
        }
        lookupBaseline = value;
        lookupDraftId = value.Id;
        LookupKind = value.Kind;
        LookupCode = value.Code;
        LookupLabel = value.LabelRaw;
        LookupSortOrder = value.SortOrder;
        LookupIsActive = value.IsActive;
        LookupReason = string.Empty;
        IsEditingLookup = true;
        StatusText = "地区・区分を編集しています。無効化しても削除されません。";
    }

    private void ClearEditingState()
    {
        pendingTempleName = null;
        pendingLookup = null;
        lookupBaseline = null;
        lookupDraftId = Guid.Empty;
        SelectedLookup = null;
        LookupCode = LookupLabel = LookupReason = string.Empty;
        LookupKind = LookupKind.District;
        LookupSortOrder = 0;
        LookupIsActive = true;
        IsEditingTemple = false;
        IsEditingLookup = false;
    }

    private void ReplaceLookups(IReadOnlyList<LookupOption> values)
    {
        applyingLookupSelection = true;
        try
        {
            Lookups.Clear();
            foreach (var value in values.OrderBy(value => value.Kind).ThenBy(value => value.SortOrder).ThenBy(value => value.LabelRaw)) Lookups.Add(value);
        }
        finally { applyingLookupSelection = false; }
    }

    private void ClearDirectoryState()
    {
        settings = null;
        settingsOwnerId = Guid.Empty;
        ClearEditingState();
        TempleName = string.Empty;
        Lookups.Clear();
        OnPropertyChanged(HasDraftChanged);
        OnPropertyChanged(CanSaveDirectoryChanged);
    }
}
