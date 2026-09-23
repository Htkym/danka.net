using System.ComponentModel;
using System.Collections.ObjectModel;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Protection;

[ViewModel]
public sealed partial class ProtectionEditor : WorkspaceEditor
{
    private static readonly PropertyChangedEventArgs CanCreateBackupChanged = new(nameof(CanCreateBackup));
    private static readonly PropertyChangedEventArgs CanExportPortableChanged = new(nameof(CanExportPortable));
    private static readonly PropertyChangedEventArgs HasDraftChanged = new(nameof(HasDraft));
    private static readonly PropertyChangedEventArgs CanManageSettingsChanged = new(nameof(CanManageSettings));
    private static readonly PropertyChangedEventArgs CanSaveProtectionConfigurationChanged = new(nameof(CanSaveProtectionConfiguration));
    private static readonly PropertyChangedEventArgs IsMaintenanceAdministratorChanged = new(nameof(IsMaintenanceAdministrator));
    private static readonly PropertyChangedEventArgs HasPendingProtectionConfigurationChanged = new(nameof(HasPendingProtectionConfiguration));
    private readonly IWorkspaceFileInteraction files;
    private ProtectionConfiguration? configuration;
    private SaveProtectionConfiguration? pendingConfiguration;
    private Guid settingsOwnerId;

    public ProtectionEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction, IWorkspaceFileInteraction files)
        : base(application, session, dispatcher, interaction)
    {
        this.files = files;
        PortableRecoveryCode = string.Empty;
        LastArchiveSummary = string.Empty;
        AutomaticBackupDirectory = string.Empty;
        AutomaticBackupIntervalMinutes = 60;
        AutomaticBackupRetainedCount = 10;
        AutoLockMinutes = 10;
        ProtectionConfigurationReason = string.Empty;
        MaintenanceRuns = [];
    }

    public override string Title => "保護と持ち出し";
    protected override Permission WritePermission => Permission.ManageSettings;
    public override bool HasDraft => configuration is not null && (pendingConfiguration is not null
        || AutomaticBackupDirectory != (configuration.BackupDirectory ?? string.Empty)
        || AutomaticBackupIntervalMinutes != configuration.BackupIntervalMinutes
        || AutomaticBackupRetainedCount != configuration.RetainedBackupCount
        || AutoLockMinutes != configuration.AutoLockMinutes
        || !string.IsNullOrWhiteSpace(ProtectionConfigurationReason));

    [Observable] public partial string PortableRecoveryCode { get; set; }
    [Observable] public partial string LastArchiveSummary { get; private set; }
    [Observable, Notify(nameof(HasDraft))] public partial string AutomaticBackupDirectory { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial int AutomaticBackupIntervalMinutes { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial int AutomaticBackupRetainedCount { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial int AutoLockMinutes { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string ProtectionConfigurationReason { get; set; }
    [Observable] public partial long CurrentContentSequence { get; private set; }
    public ObservableCollection<MaintenanceRunDetails> MaintenanceRuns { get; }
    public bool CanCreateBackup => CanRead && Session.Current is { Role: UserRole.Administrator };
    public bool CanExportPortable => CanRead && Session.Current is { Role: UserRole.Administrator };
    public bool IsMaintenanceAdministrator => Session.Current is { Role: UserRole.Administrator };
    public bool CanManageSettings => CanRead && IsMaintenanceAdministrator;
    public bool CanSaveProtectionConfiguration => CanManageSettings && configuration is not null;
    public bool HasPendingProtectionConfiguration => pendingConfiguration is not null;

    protected override async Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (lease.User.Role != UserRole.Administrator)
        {
            Apply(lease, () =>
            {
                ClearPrivateLists();
                StatusText = "バックアップの作成・持ち出し・設定・履歴の確認は管理者が行います。自動バックアップは画面ロック中も継続します。";
            });
            return;
        }
        var overview = await Application.SendAsync(new GetProtectionOverview(), cancellationToken);
        Apply(lease, () =>
        {
            if (HasDraft)
            {
                ReplaceRuns(overview.Runs);
                CurrentContentSequence = overview.CurrentContentSequence;
                StatusText = "未保存の自動バックアップ設定を保持しています。";
                return;
            }
            LoadOverview(overview, lease.User.UserId);
            StatusText = "バックアップと自動バックアップ設定を確認できます。";
        });
    }

    protected override async Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        var retrying = pendingConfiguration is not null;
        var request = GetSaveProtectionConfigurationRequest();
        try { await Application.SendAsync(request, cancellationToken); }
        catch (UseCaseException)
        {
            if (!retrying) ClearFailedConfigurationSave(request);
            throw;
        }
        var overview = await Application.SendAsync(new GetProtectionOverview(), cancellationToken);
        Apply(lease, () =>
        {
            LoadOverview(overview, lease.User.UserId);
            StatusText = "自動バックアップ設定を保存しました。";
        });
    }

    [Command(CanExecute = nameof(CanManageSettings))]
    private Task RefreshProtectionOverviewAsync(CancellationToken cancellationToken) => RunAsync(Permission.ManageSettings, async (lease, token) =>
    {
        var overview = await Application.SendAsync(new GetProtectionOverview(), token);
        Apply(lease, () =>
        {
            if (HasDraft)
            {
                ReplaceRuns(overview.Runs);
                CurrentContentSequence = overview.CurrentContentSequence;
                StatusText = "未保存の自動バックアップ設定を保持しています。";
                return;
            }
            LoadOverview(overview, lease.User.UserId);
            StatusText = "自動バックアップ設定と履歴を更新しました。";
        });
    }, cancellationToken);

    [Command(CanExecute = nameof(CanManageSettings))]
    private Task ChooseAutomaticBackupDirectoryAsync(CancellationToken cancellationToken) => RunAsync(Permission.ManageSettings, async (lease, token) =>
    {
        var directory = await Interaction.ChooseDirectoryAsync(token);
        token.ThrowIfCancellationRequested();
        Session.EnsureCurrent(lease);
        if (!string.IsNullOrWhiteSpace(directory)) Apply(lease, () => AutomaticBackupDirectory = directory);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanManageSettings))]
    private Task ClearAutomaticBackupDirectoryAsync(CancellationToken cancellationToken) => RunAsync(Permission.ManageSettings, (lease, _) =>
    {
        Apply(lease, () => AutomaticBackupDirectory = string.Empty);
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanSaveProtectionConfiguration))]
    private Task SaveProtectionConfigurationAsync(CancellationToken cancellationToken) => SaveAsync(cancellationToken);

    [Command(CanExecute = nameof(CanManageSettings))]
    private async Task ReloadProtectionOverviewAfterDiscardingDraftAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RefreshProtectionOverviewAsync(cancellationToken);
    }

    [Command]
    public Task CreateBackupAsync(CancellationToken cancellationToken = default) => RunAsync(Permission.BackupOrRestore, async (lease, token) =>
    {
        var destination = await files.ChooseOutputPathAsync("danka-backup", ".dankabackup", token);
        if (string.IsNullOrWhiteSpace(destination)) return;
        Session.EnsureCurrent(lease);
        var result = await Application.SendAsync(new CreateBackup(destination), token);
        Apply(lease, () => SetArchiveResult(result, "バックアップを保存しました。"));
    }, cancellationToken);

    [Command]
    public Task ExportPortableAsync(CancellationToken cancellationToken = default) => RunAsync(Permission.PortableExportOrImport, async (lease, token) =>
    {
        var recoveryCode = PortableRecoveryCode;
        try
        {
            if (string.IsNullOrWhiteSpace(recoveryCode)) throw new UseCaseException("RECOVERY_CODE_REQUIRED", "可搬形式を作成するには回復コードを入力してください。");
            if (!await Interaction.ConfirmAsync("全個人情報を可搬形式で持ち出す", "全データを別の保存先へ持ち出せる形式で保存します。保存先と取扱範囲を確認してください。", token)) return;
            var destination = await files.ChooseOutputPathAsync("danka-portable", ".dankaexport", token);
            if (string.IsNullOrWhiteSpace(destination)) return;
            Session.EnsureCurrent(lease);
            if (recoveryCode != PortableRecoveryCode) throw new UseCaseException("RECOVERY_CODE_CHANGED", "回復コードが変更されています。もう一度実行してください。");
            var result = await Application.SendAsync(new ExportPortable(destination, recoveryCode, PersonalDataExportConfirmed: true), token);
            Apply(lease, () => SetArchiveResult(result, "可搬形式を保存しました。"));
        }
        finally { PortableRecoveryCode = string.Empty; }
    }, cancellationToken);

    protected override void ClearDraft()
    {
        PortableRecoveryCode = string.Empty;
        pendingConfiguration = null;
        ProtectionConfigurationReason = string.Empty;
        if (configuration is { } value)
        {
            AutomaticBackupDirectory = value.BackupDirectory ?? string.Empty;
            AutomaticBackupIntervalMinutes = value.BackupIntervalMinutes;
            AutomaticBackupRetainedCount = value.RetainedBackupCount;
            AutoLockMinutes = value.AutoLockMinutes;
        }
        OnPropertyChanged(HasDraftChanged);
        OnPropertyChanged(HasPendingProtectionConfigurationChanged);
    }

    protected override void ClearPrivateLists()
    {
        PortableRecoveryCode = string.Empty;
        MaintenanceRuns.Clear();
        if (Session.Current is { } user && settingsOwnerId != Guid.Empty && settingsOwnerId != user.UserId)
            ClearProtectionState();
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        PortableRecoveryCode = string.Empty;
        return base.OnDeactivatedAsync();
    }

    protected override ValueTask OnActivatedAsync(ActivationScope scope, CancellationToken cancellationToken)
    {
        if (Session.Current is { } user && settingsOwnerId != Guid.Empty && settingsOwnerId != user.UserId)
            ClearProtectionState();
        return base.OnActivatedAsync(scope, cancellationToken);
    }

    protected override void NotifyCommands()
    {
        base.NotifyCommands();
        OnPropertyChanged(CanCreateBackupChanged);
        OnPropertyChanged(CanExportPortableChanged);
        OnPropertyChanged(CanManageSettingsChanged);
        OnPropertyChanged(CanSaveProtectionConfigurationChanged);
        OnPropertyChanged(IsMaintenanceAdministratorChanged);
        CreateBackupCommand.NotifyCanExecuteChanged();
        ExportPortableCommand.NotifyCanExecuteChanged();
        RefreshProtectionOverviewCommand.NotifyCanExecuteChanged();
        ChooseAutomaticBackupDirectoryCommand.NotifyCanExecuteChanged();
        ClearAutomaticBackupDirectoryCommand.NotifyCanExecuteChanged();
        SaveProtectionConfigurationCommand.NotifyCanExecuteChanged();
        ReloadProtectionOverviewAfterDiscardingDraftCommand.NotifyCanExecuteChanged();
    }

    private void SetArchiveResult(WorkspaceArchiveResult result, string action)
    {
        LastArchiveSummary = $"入力内容連番: {result.SnapshotContentSequence:N0} / {result.BytesWritten:N0} バイト";
        StatusText = action;
    }

    private SaveProtectionConfiguration GetSaveProtectionConfigurationRequest()
    {
        var current = configuration ?? throw new UseCaseException("PROTECTION_CONFIGURATION_REQUIRED", "自動バックアップ設定を読み込んでから保存してください。");
        if (AutomaticBackupIntervalMinutes is < 1 or > 1440) throw new UseCaseException("VALIDATION_FAILED", "自動バックアップの間隔は 1 分から 1,440 分で入力してください。");
        if (AutomaticBackupRetainedCount is < 1 or > 1000) throw new UseCaseException("VALIDATION_FAILED", "保持件数は 1 件から 1,000 件で入力してください。");
        if (AutoLockMinutes is < 1 or > 1440) throw new UseCaseException("VALIDATION_FAILED", "自動ロック時間は 1 分から 1,440 分で入力してください。");
        if (string.IsNullOrWhiteSpace(ProtectionConfigurationReason)) throw new UseCaseException("VALIDATION_FAILED", "設定を保存する理由を入力してください。");
        var directory = string.IsNullOrWhiteSpace(AutomaticBackupDirectory) ? null : AutomaticBackupDirectory;
        if (pendingConfiguration is { } request)
        {
            if (request.ExpectedRevision == current.Revision && request.BackupDirectory == directory
                && request.BackupIntervalMinutes == AutomaticBackupIntervalMinutes && request.RetainedBackupCount == AutomaticBackupRetainedCount
                && request.AutoLockMinutes == AutoLockMinutes
                && request.Reason == ProtectionConfigurationReason) return request;
            throw new UseCaseException("PROTECTION_SAVE_CONFIRMATION_REQUIRED", "前の保存結果を確認中です。入力を変更せずに保存を再試行するか、入力を破棄して更新してください。");
        }
        var created = new SaveProtectionConfiguration(Guid.NewGuid(), current.Revision, directory,
            AutomaticBackupIntervalMinutes, AutomaticBackupRetainedCount, AutoLockMinutes, ProtectionConfigurationReason);
        pendingConfiguration = created;
        OnPropertyChanged(HasDraftChanged);
        OnPropertyChanged(HasPendingProtectionConfigurationChanged);
        return created;
    }

    private void ClearFailedConfigurationSave(SaveProtectionConfiguration request)
    {
        if (pendingConfiguration != request) return;
        pendingConfiguration = null;
        OnPropertyChanged(HasDraftChanged);
        OnPropertyChanged(HasPendingProtectionConfigurationChanged);
    }

    private void LoadOverview(ProtectionOverview overview, Guid ownerId)
    {
        configuration = overview.Configuration;
        settingsOwnerId = ownerId;
        AutomaticBackupDirectory = configuration.BackupDirectory ?? string.Empty;
        AutomaticBackupIntervalMinutes = configuration.BackupIntervalMinutes;
        AutomaticBackupRetainedCount = configuration.RetainedBackupCount;
        AutoLockMinutes = configuration.AutoLockMinutes;
        ProtectionConfigurationReason = string.Empty;
        pendingConfiguration = null;
        CurrentContentSequence = overview.CurrentContentSequence;
        ReplaceRuns(overview.Runs);
        OnPropertyChanged(HasDraftChanged);
        OnPropertyChanged(CanSaveProtectionConfigurationChanged);
        OnPropertyChanged(HasPendingProtectionConfigurationChanged);
    }

    private void ReplaceRuns(IReadOnlyList<MaintenanceRunDetails> runs)
    {
        MaintenanceRuns.Clear();
        foreach (var run in runs) MaintenanceRuns.Add(run);
    }

    private void ClearProtectionState()
    {
        configuration = null;
        pendingConfiguration = null;
        settingsOwnerId = Guid.Empty;
        AutomaticBackupDirectory = string.Empty;
        AutomaticBackupIntervalMinutes = 60;
        AutomaticBackupRetainedCount = 10;
        AutoLockMinutes = 10;
        ProtectionConfigurationReason = string.Empty;
        CurrentContentSequence = 0;
        MaintenanceRuns.Clear();
        OnPropertyChanged(HasDraftChanged);
        OnPropertyChanged(CanSaveProtectionConfigurationChanged);
        OnPropertyChanged(HasPendingProtectionConfigurationChanged);
    }
}
