using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;

namespace Danka.NET.UI.WinUI;

internal sealed class ProtectionWorkspace : WorkspaceComponent
{
    private ProtectionOverview? overview;
    private ProtectionEdit? baseline;
    private ProtectionEdit? draft;
    private SaveProtectionConfiguration? pending;
    private string reason = "";
    private bool exporting, checkingCode;
    private string recoveryCode = "";
    private MaintenanceRunDetails? selected;
    private int filter;
    private int historyGeneration;
    private bool stale;

    protected override bool Dirty => pending is not null || draft != baseline;
    protected override bool CanSave => Dirty && Allowed(Permission.ManageSettings) && !string.IsNullOrWhiteSpace(reason);

    protected override async Task LoadAsync(CancellationToken ct)
    {
        if (!Allowed(Permission.ManageSettings)) return;
        overview = await OverviewAsync(ct);
        Runtime.BackupChanged += BackupChanged;
    }

    private Task<ProtectionOverview> OverviewAsync(CancellationToken ct) =>
        Send(Permission.ManageSettings, (bus, token) => bus.SendAsync(new GetProtectionOverview(), token), ct);

    private void BackupChanged() => _ = UpdateHistoryAsync(CancellationToken.None);

    private async Task UpdateHistoryAsync(CancellationToken ct)
    {
        if (ct.IsCancellationRequested || overview is null) return;
        var generation = ++historyGeneration;
        try
        {
            var recent = await OverviewAsync(ct);
            if (generation != historyGeneration) return;
            overview = recent;
            if (selected is { } current) selected = recent.Runs.FirstOrDefault(run => run.Id == current.Id);
            stale = false;
        }
        catch
        {
            if (ct.IsCancellationRequested || generation != historyGeneration || overview is null || Runtime.Session.Current is null) return;
            stale = true;
        }
        Changed();
    }

    protected override Element View()
    {
        if (!Allowed(Permission.ManageSettings)) return Empty("バックアップ・持出し・履歴の確認は管理者が行います。");
        if (overview is null) return string.IsNullOrEmpty(Error) ? Label("読み込み中") : Empty("保全の状態を読み込めませんでした。", Btn("RetryProtection", "再試行", () => Run(LoadAsync)));
        var config = overview.Configuration;
        var main = Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
            VStack(12,
                Toolbar(
                    Btn("CreateBackup", "今すぐ暗号化バックアップ", () => Navigate(BackupAsync), Allowed(Permission.BackupOrRestore), true),
                    Btn("AutomaticBackupSettings", "自動バックアップ設定", OpenSettings),
                    Badge(config.BackupDirectory is null ? "未設定" : $"{config.BackupIntervalMinutes:N0}分ごと ・ {config.RetainedBackupCount:N0}件保持",
                        config.BackupDirectory is null),
                    Btn("OpenPortableExport", "可搬形式の持出し", OpenExport, Allowed(Permission.PortableExportOrImport))),
                Runtime.Backup.ErrorCode == AutomaticBackupResult.DestinationUnavailable
                    ? Label("自動バックアップ先に接続できません。ドライブの接続と保存先のフォルダーを確認してください。", 14)
                        .TextWrapping().AutomationId("BackupDestinationWarning")
                    : null,
                Toolbar(
                    Label("実行履歴", 16, true),
                    Btn("InspectIntegrity", "整合性を点検", () => Run(InspectAsync)),
                    Btn("CheckRecovery", "回復コードを照合", () => Close(() => { Discard(); checkingCode = true; })),
                    Switcher("MaintenanceFilter", ["すべて", "自動", "手動", "要確認"], filter, value =>
                    {
                        filter = value;
                        if (selected is not null && !Matches(selected)) selected = null;
                        Changed();
                    }),
                    Label($"最新50件まで ・ 現在の連番 {overview.CurrentContentSequence:N0}", 12)),
                stale ? Toolbar(Badge("履歴を更新できませんでした。", true),
                    Btn("RetryMaintenanceHistory", "再試行", () => Run(UpdateHistoryAsync))) : null)
                .Margin(bottom: 12),
            History(overview.Runs).Grid(row: 1));

        return Split(main, draft is not null || checkingCode || exporting || selected is not null ? Editor : null);
    }

    private Element Editor()
    {
        if (draft is { } edit)
            return Detail("自動バックアップと自動ロック", Settings(edit), Escape, "設定を保存",
                Dirty ? reason : null, Dirty ? text => { if (!Busy && Dirty) { reason = text; DetailChanged(); } } : null);
        if (checkingCode)
            return Detail("回復コードの照合", VStack(12,
                Secret("CheckRecoveryCode", "控えた回復コード", recoveryCode, value => { if (!Busy && checkingCode) recoveryCode = value; }),
                Btn("ConfirmRecoveryCode", "照合する", () => Run(VerifyCodeAsync))), Escape);
        if (exporting)
            return Detail("可搬形式の持出し", VStack(12,
                Badge("可搬形式には全個人情報が含まれます。", true),
                Secret("PortableRecoveryCode", "回復コード", recoveryCode, value => { if (!Busy && exporting) { recoveryCode = value; DetailChanged(); } }),
                Btn("ExportPortable", "可搬形式を保存", () => Run(ExportAsync),
                    Allowed(Permission.PortableExportOrImport) && !string.IsNullOrWhiteSpace(recoveryCode), true)), Escape);
        return Detail(Kind(selected!.Kind), RunDetails(selected), Escape);
    }

    private Element History(IReadOnlyList<MaintenanceRunDetails> all)
    {
        var rows = filter == 0 ? all : all.Where(Matches).ToArray();
        if (rows.Count == 0) return Empty(all.Count == 0 ? "実行履歴はまだありません。" : "条件に合う履歴がありません。");
        return Table("MaintenanceRunsGrid", rows, run => run.Id.ToString(),
            run => Close(() =>
            {
                Discard();
                selected = overview?.Runs.FirstOrDefault(item => item.Id == run.Id);
            }),
            ("状態", 124, run => RunStatus(run)),
            ("種類", 152, run => Kind(run.Kind)),
            ("契機", 104, run => Trigger(run.Trigger)),
            ("開始日時", 172, run => LocalTime(run.StartedAtUtc)),
            ("所要時間", 120, Duration),
            ("連番", 92, run => run.SnapshotSequence),
            ("エラー", 224, run => run.ErrorCode),
            ("出力先", 280, Output));
    }

    private bool Matches(MaintenanceRunDetails run) => filter switch
    {
        1 => run.Trigger != MaintenanceTrigger.Manual,
        2 => run.Trigger == MaintenanceTrigger.Manual,
        3 => run.Status is MaintenanceStatus.Failed or MaintenanceStatus.Interrupted || run.ErrorCode is not null,
        _ => true
    };

    private static Element RunDetails(MaintenanceRunDetails run) => VStack(12,
        Toolbar(RunStatus(run).Display(), Label(Trigger(run.Trigger))),
        Label($"開始　{LocalTime(run.StartedAtUtc)}"),
        Label($"終了　{(run.FinishedAtUtc is { } end ? LocalTime(end) : "—")}"),
        Label($"所要時間　{Duration(run)}"),
        Label($"連番　{run.SnapshotSequence:N0}"),
        Label("出力先", 16, true),
        TextBlock(Output(run)).TextWrapping().IsTextSelectionEnabled().AutomationId("MaintenanceOutput").AutomationName("出力先"),
        run.ErrorCode is { } code
            ? VStack(8, Label("エラー詳細", 16, true), Label(code), Label(code switch
            {
                "BACKUP_RETENTION_FAILED" or "BACKUP_RETENTION_CANCELLED" => "バックアップは完了しました。保存先の保持件数と空き容量を確認してください。",
                "MAINTENANCE_INTERRUPTED" or "MAINTENANCE_CANCELLED" => "処理が中断されました。保存先を確認して再実行してください。",
                _ => "保存先の接続、空き容量、アクセス権を確認してください。"
            })) : null);

    private static string LocalTime(DateTimeOffset instant) => instant.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss");

    private static string Duration(MaintenanceRunDetails run) => run.FinishedAtUtc is { } end
        ? $"{(end - run.StartedAtUtc).TotalSeconds:N2} 秒" : "—";

    private static string Output(MaintenanceRunDetails run) => run.OutputReference ??
        (run.Kind == MaintenanceKind.Backup && run.Trigger != MaintenanceTrigger.Manual &&
            run.Status == MaintenanceStatus.Succeeded ? "保持件数を超えたため整理済み" : "—");

    private static string Kind(MaintenanceKind kind) => kind switch
    {
        MaintenanceKind.Backup => "バックアップ",
        MaintenanceKind.Restore => "復旧",
        MaintenanceKind.PortableExport => "可搬書出し",
        MaintenanceKind.PortableImport => "可搬取込",
        _ => kind.ToString()
    };

    private static string Trigger(MaintenanceTrigger trigger) => trigger switch
    {
        MaintenanceTrigger.Manual => "手動",
        MaintenanceTrigger.Scheduled => "定期",
        MaintenanceTrigger.Startup => "起動時",
        _ => trigger.ToString()
    };

    private static StatusCell RunStatus(MaintenanceRunDetails run) => run.Status switch
    {
        MaintenanceStatus.Running => new("実行中"),
        MaintenanceStatus.Succeeded when run.ErrorCode is not null => new("成功・要確認", true),
        MaintenanceStatus.Succeeded => new("成功"),
        MaintenanceStatus.Failed => new("失敗", true),
        _ => new("中断", true)
    };

    private void OpenSettings()
    {
        if (draft is not null) return;
        Close(() =>
        {
            Discard();
            draft = baseline = ProtectionEdit.From(overview!.Configuration);
        });
    }

    private Element Settings(ProtectionEdit input) => VStack(12,
        Label("自動バックアップ先", 16, true),
        TextBlock(input.Directory.Length == 0 ? "未設定" : input.Directory).TextWrapping().IsTextSelectionEnabled()
            .AutomationId("AutomaticBackupDirectory").AutomationName("自動バックアップ先"),
        Toolbar(Btn("ChooseAutomaticBackupDirectory", "保存先を選択", () => Run(ChooseDirectoryAsync)),
            Btn("ClearAutomaticBackupDirectory", "未設定にする", () => Change(current => current with { Directory = "" }), input.Directory.Length != 0)),
        Field("AutomaticBackupIntervalMinutes", "実行間隔（1～1,440分）", input.Interval, value => Change(current => current with { Interval = value })),
        Field("AutomaticBackupRetainedCount", "保持件数（1～1,000件）", input.Retained, value => Change(current => current with { Retained = value })),
        Label("保持件数を超えた自動バックアップは古い順に整理します。", 12),
        Field("AutoLockMinutes", "無操作時の自動ロック（1～1,440分）", input.Idle, value => Change(current => current with { Idle = value })));

    private void Change(Func<ProtectionEdit, ProtectionEdit> update)
    {
        if (!Busy && draft is { } current) Edit(update(current));
    }

    private void Edit(ProtectionEdit value)
    {
        draft = value;
        if (!Dirty) reason = "";
        DetailChanged();
    }

    private async Task ChooseDirectoryAsync(CancellationToken ct)
    {
        var target = draft;
        var path = await Runtime.Interaction.ChooseDirectoryAsync(ct);
        EnsureActive(ct);
        if (target is not null && draft == target && !string.IsNullOrWhiteSpace(path))
            Edit(target with { Directory = path });
    }

    protected override async Task SaveAsync(CancellationToken ct)
    {
        if (draft is not { } input || !CanSave)
            throw new UseCaseException("VALIDATION_FAILED", "設定の変更理由を入力してください。");
        var request = input.Request(pending?.OperationId ?? Operation((input, reason)), reason);
        if (pending is not null && pending != request)
            throw new UseCaseException("SAVE_CONFIRMATION_REQUIRED", "前回と同じ入力で保存を再試行するか、入力を破棄してください。");
        var retry = pending is not null;
        pending = request;
        ProtectionConfiguration saved;
        try { saved = await Send(Permission.ManageSettings, (bus, token) => bus.SendAsync(request, token), ct); }
        catch (UseCaseException) when (!retry)
        {
            pending = null;
            throw;
        }
        overview = overview! with { Configuration = saved };
        Discard();
        Status = "自動バックアップと自動ロックの設定を保存しました。";
        Runtime.RefreshBackup();
        await UpdateHistoryAsync(ct);
    }

    private async Task InspectAsync(CancellationToken ct)
    {
        var count = await Send(Permission.BackupOrRestore, (bus, token) => bus.SendAsync(new VerifyIntegrity(), token), ct);
        EnsureActive(ct);
        Status = $"台帳と地図素材、現在の保存先の自動バックアップ {count} 件を点検しました。異常はありません。";
    }

    private async Task VerifyCodeAsync(CancellationToken ct)
    {
        var code = recoveryCode;
        var matches = await Send(Permission.BackupOrRestore, (bus, token) => bus.SendAsync(new VerifyRecoveryCode(code), token), ct);
        EnsureActive(ct);
        if (!checkingCode || code != recoveryCode) return;
        Discard();
        Status = matches ? "回復コードがこの台帳の鍵と一致しました。" : "回復コードが一致しません。控えを確認してください。";
    }

    private void OpenExport()
    {
        if (exporting) return;
        Close(() => { Discard(); exporting = true; });
    }

    private async Task BackupAsync(CancellationToken ct)
    {
        Discard();
        var destination = await Runtime.Files.ChooseOutputPathAsync("danka-backup", ".dankabackup", ct);
        EnsureActive(ct);
        if (string.IsNullOrWhiteSpace(destination)) return;
        try
        {
            var result = await Send(Permission.BackupOrRestore, (bus, token) => bus.SendAsync(new CreateBackup(destination), token), ct);
            ShowArchive("暗号化バックアップ", result);
            await Runtime.Files.OfferOutputActionsAsync(destination, ct);
        }
        finally { await UpdateHistoryAsync(ct); }
    }

    private async Task ExportAsync(CancellationToken ct)
    {
        var code = recoveryCode;
        try
        {
            if (!exporting || string.IsNullOrWhiteSpace(code)) return;
            var destination = await Runtime.Files.ChooseOutputPathAsync("danka-portable", ".dankaexport", ct);
            EnsureActive(ct);
            if (string.IsNullOrWhiteSpace(destination)) return;
            var confirmed = await Runtime.Interaction.ConfirmAsync("全個人情報を持ち出しますか。",
                $"可搬形式には全個人情報が含まれます。保存先と受け渡し先を確認してください。\n{destination}", ct);
            EnsureActive(ct);
            if (!confirmed || !exporting || code != recoveryCode) return;
            var request = new ExportPortable(destination, code, PersonalDataExportConfirmed: true);
            try
            {
                var result = await Send(Permission.PortableExportOrImport, (bus, token) => bus.SendAsync(request, token), ct);
                exporting = false;
                recoveryCode = "";
                ShowArchive("可搬形式のファイル", result);
                await Runtime.Files.OfferOutputActionsAsync(destination, ct);
            }
            finally { await UpdateHistoryAsync(ct); }
        }
        finally { recoveryCode = ""; }
    }

    private void ShowArchive(string name, WorkspaceArchiveResult result)
    {
        filter = 0;
        Status = $"{name}を保存しました。連番 {result.SnapshotContentSequence:N0} ・ {result.BytesWritten:N0} バイト";
    }

    protected override void Escape()
    {
        if (draft is not null || selected is not null || exporting || checkingCode) Close(Discard);
    }

    protected override void Discard()
    {
        draft = baseline = null;
        pending = null;
        reason = recoveryCode = "";
        selected = null;
        exporting = checkingCode = false;
    }

    protected override void OnUnmount()
    {
        Runtime.BackupChanged -= BackupChanged;
        historyGeneration++;
        overview = null;
        Discard();
    }
}
