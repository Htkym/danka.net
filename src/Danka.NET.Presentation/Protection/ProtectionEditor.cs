using System.ComponentModel;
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
    private readonly IWorkspaceFileInteraction files;

    public ProtectionEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction, IWorkspaceFileInteraction files)
        : base(application, session, dispatcher, interaction)
    {
        this.files = files;
        PortableRecoveryCode = string.Empty;
        LastArchiveSummary = string.Empty;
    }

    public override string Title => "保護と持ち出し";
    protected override Permission WritePermission => Permission.BackupOrRestore;
    public override bool HasDraft => false;

    [Observable] public partial string PortableRecoveryCode { get; set; }
    [Observable] public partial string LastArchiveSummary { get; private set; }
    public bool CanCreateBackup => CanRead && Session.Current is { Role: UserRole.Administrator };
    public bool CanExportPortable => CanRead && Session.Current is { Role: UserRole.Administrator };

    protected override Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        Apply(lease, () => StatusText = "バックアップまたは可搬形式の持ち出しを選択してください。");
        return Task.CompletedTask;
    }

    protected override Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken) => Task.CompletedTask;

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

    protected override void ClearDraft() => PortableRecoveryCode = string.Empty;
    protected override void ClearPrivateLists() => PortableRecoveryCode = string.Empty;

    protected override ValueTask OnDeactivatedAsync()
    {
        PortableRecoveryCode = string.Empty;
        return base.OnDeactivatedAsync();
    }

    protected override void NotifyCommands()
    {
        base.NotifyCommands();
        OnPropertyChanged(CanCreateBackupChanged);
        OnPropertyChanged(CanExportPortableChanged);
        CreateBackupCommand.NotifyCanExecuteChanged();
        ExportPortableCommand.NotifyCanExecuteChanged();
    }

    private void SetArchiveResult(WorkspaceArchiveResult result, string action)
    {
        LastArchiveSummary = $"入力内容連番: {result.SnapshotContentSequence:N0} / {result.BytesWritten:N0} バイト";
        StatusText = action;
    }
}
