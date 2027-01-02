using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

internal sealed class ProtectionWorkspace : WorkspaceComponent
{
    private ProtectionOverview? overview;
    private ProtectionEdit? baseline;
    private ProtectionEdit? draft;
    private SaveProtectionConfiguration? pending;
    private bool customInterval, customRetained;
    private bool exporting, checkingCode;
    private string recoveryCode = "";
    private MaintenanceRunDetails? selected;
    private int filter;
    private int historyGeneration;
    private bool stale;

    protected override bool Dirty => pending is not null || draft != baseline;
    protected override bool CanSave => Dirty && Allowed(Permission.ManageSettings);
    protected override object? AutoSaveTarget => draft is null ? null : overview?.Configuration.Id;

    protected override Func<Guid, CancellationToken, Task<Action>>? CaptureAutoSave()
    {
        if (draft is not { } input) return null;
        var request = input.Request(Guid.Empty);
        return async (operation, ct) =>
        {
            var saved = await Send(Permission.ManageSettings, (bus, token) =>
                bus.SendAsync(request with { OperationId = operation }, token), ct);
            return () =>
            {
                baseline = input with { Revision = saved.Revision };
                draft = draft! with { Revision = saved.Revision };
                ApplySettings(saved);
            };
        };
    }

    private void ApplySettings(ProtectionConfiguration saved)
    {
        historyGeneration++;
        overview = overview! with { Configuration = saved };
        Runtime.RefreshBackup();
    }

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
            if (generation != historyGeneration || overview is null) return;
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
        if (!Allowed(Permission.ManageSettings)) return Empty("バックアップの作成と履歴の確認は管理者が行います。");
        if (overview is null) return string.IsNullOrEmpty(Error) ? Label("読み込み中") : Empty("バックアップの状態を読み込めませんでした。", Btn("RetryProtection", "再試行", () => Run(LoadAsync)));
        var config = overview.Configuration;
        var main = Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            VStack(12,
                Pair(Btn("CreateBackup", "今すぐ控え（バックアップ）を作る", () => Navigate(BackupAsync),
                        Allowed(Permission.BackupOrRestore), true).HAlign(HorizontalAlignment.Stretch).Padding(16, 20),
                    Btn("OpenPortableExport", "別のパソコンへ移すファイルを作る", OpenExport,
                        Allowed(Permission.PortableExportOrImport)).HAlign(HorizontalAlignment.Stretch).Padding(16, 20)),
                Toolbar(Btn("AutomaticBackupSettings", "自動バックアップ設定", OpenSettings),
                    Badge(config.BackupDirectory is null ? "自動バックアップはオフ" :
                        $"{config.BackupIntervalMinutes:N0}分ごと ・ 直近 {config.RetainedBackupCount:N0} 回", config.BackupDirectory is null)),
                Runtime.Backup.ErrorCode == AutomaticBackupResult.DestinationUnavailable
                    ? Label("自動バックアップ先に接続できません。ドライブの接続と保存先のフォルダーを確認してください。", 14)
                        .TextWrapping().AutomationId("BackupDestinationWarning")
                    : null,
                Toolbar(
                    Label("実行履歴", 16, true),
                    Switcher("MaintenanceFilter", ["すべて", "自動", "手動", "要確認"], filter, value =>
                    {
                        filter = value;
                        if (selected is not null && !Matches(selected)) selected = null;
                        Changed();
                    }),
                    Label("最新50件まで", 12)),
                stale ? Toolbar(Badge("履歴を更新できませんでした。", true),
                    Btn("RetryMaintenanceHistory", "再試行", () => Run(UpdateHistoryAsync))) : null)
                .Margin(bottom: 12),
            History(overview.Runs).Grid(row: 1),
            Expander("くわしい管理・点検", Toolbar(
                Btn("CheckRecovery", "回復コードを確認する", () => Close(() => { Discard(); checkingCode = true; })),
                Btn("InspectIntegrity", "台帳データを点検する", () => Navigate(InspectAsync))))
                .AutomationId("MoreMaintenance").Grid(row: 2).Margin(top: 12));

        return Split(main, draft is not null || checkingCode || exporting || selected is not null ? Editor : null);
    }

    private Element Editor()
    {
        if (draft is { } edit)
            return Detail("自動バックアップ設定", Settings(edit), Escape, "設定を保存");
        if (checkingCode)
            return Detail("回復コードの確認", VStack(12,
                Secret("CheckRecoveryCode", "控えた回復コード", recoveryCode, value => { if (!Busy && checkingCode) recoveryCode = value; }),
                Btn("ConfirmRecoveryCode", "照合する", () => Run(VerifyCodeAsync))), Escape);
        if (exporting)
            return Detail("別のパソコンへ移すファイルを作る", VStack(12,
                Badge("移行用ファイルには全員の個人情報が含まれます。", true),
                Secret("PortableRecoveryCode", "回復コード", recoveryCode, value => { if (!Busy && exporting) { recoveryCode = value; DetailChanged(); } }),
                Btn("ExportPortable", "移行用ファイルを保存", () => Run(ExportAsync),
                    Allowed(Permission.PortableExportOrImport) && !string.IsNullOrWhiteSpace(recoveryCode), true)), Escape);
        return Detail(DisplayText.Of(selected!.Kind), RunDetails(selected), Escape);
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
            ("日時", 172, run => LocalTime(run.StartedAtUtc)),
            ("内容", 200, run => DisplayText.Of(run.Kind)),
            ("結果", 124, run => RunStatus(run)),
            ("メッセージ", 420, run => FriendlyMaintenanceError(run.ErrorCode)));
    }

    private bool Matches(MaintenanceRunDetails run) => filter switch
    {
        1 => run.Trigger != MaintenanceTrigger.Manual,
        2 => run.Trigger == MaintenanceTrigger.Manual,
        3 => run.Status is MaintenanceStatus.Failed or MaintenanceStatus.Interrupted || run.ErrorCode is not null,
        _ => true
    };

    private static Element RunDetails(MaintenanceRunDetails run) => VStack(12,
        Toolbar(RunStatus(run).Display(), Label(DisplayText.Of(run.Trigger))),
        Label($"開始　{LocalTime(run.StartedAtUtc)}"),
        Label($"終了　{(run.FinishedAtUtc is { } end ? LocalTime(end) : "—")}"),
        Label($"所要時間　{Duration(run)}"),
        Label("出力先", 16, true),
        TextBlock(Output(run)).TextWrapping().IsTextSelectionEnabled().AutomationId("MaintenanceOutput").AutomationName("出力先"),
        run.ErrorCode is { } code ? Label(FriendlyMaintenanceError(code)) : null);

    private static string LocalTime(DateTimeOffset instant) => instant.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss");

    private static string Duration(MaintenanceRunDetails run) => run.FinishedAtUtc is { } end
        ? $"{(end - run.StartedAtUtc).TotalSeconds:N2} 秒" : "—";

    private static string Output(MaintenanceRunDetails run) => run.OutputReference ??
        (run.Kind == MaintenanceKind.Backup && run.Trigger != MaintenanceTrigger.Manual &&
            run.Status == MaintenanceStatus.Succeeded ? "残す回数を超えたため整理済み" : "—");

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
        SettingToggle("AutomaticBackupEnabled", "自動バックアップ", input.Directory.Length != 0, enabled =>
        {
            if (enabled) Run(ChooseDirectoryAsync);
            else Change(current => current with { Directory = "" });
        }),
        Label("保存先フォルダー", 16, true),
        TextBlock(input.Directory.Length == 0 ? "未設定" : input.Directory).TextWrapping().IsTextSelectionEnabled()
            .AutomationId("AutomaticBackupDirectory").AutomationName("自動バックアップ先"),
        Btn("ChooseAutomaticBackupDirectory", input.Directory.Length == 0 ? "保存先を選んでオンにする" : "保存先を変更する",
            () => Run(ChooseDirectoryAsync)),
        PresetField("AutomaticBackupIntervalPreset", "実行する間隔", "AutomaticBackupIntervalMinutes", "間隔（1〜1,440分）",
            SettingPreset.Intervals, input.Interval, customInterval, flag => customInterval = flag,
            text => Change(current => current with { Interval = text })),
        PresetField("AutomaticBackupRetainedPreset", "残しておく回数", "AutomaticBackupRetainedCount", "回数（1〜1,000回）",
            SettingPreset.Retentions, input.Retained, customRetained, flag => customRetained = flag,
            text => Change(current => current with { Retained = text })),
        Label("指定した回数を超えた自動バックアップは古い順に整理します。", 12));

    private void Change(Func<ProtectionEdit, ProtectionEdit> update)
    {
        if (!Busy && draft is { } current) Edit(update(current));
    }

    private void Edit(ProtectionEdit value)
    {
        draft = value;
        NotifyDraftChanged();
        DetailChanged();
    }

    private async Task ChooseDirectoryAsync(CancellationToken ct)
    {
        var target = draft;
        var path = await Runtime.Interaction.ChooseDirectoryAsync(ct);
        EnsureActive(ct);
        if (target is not null && draft is { } current && current.Directory == target.Directory && !string.IsNullOrWhiteSpace(path))
            Edit(current with { Directory = path });
    }

    protected override async Task SaveAsync(CancellationToken ct)
    {
        if (draft is not { } input || !CanSave)
            throw new UseCaseException("VALIDATION_FAILED", "設定の内容を確認してください。");
        var request = input.Request(pending?.OperationId ?? Operation(input));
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
        ApplySettings(saved);
        Discard();
        Status = "自動バックアップの設定を保存しました。";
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
                $"移行用ファイルには全員の個人情報が含まれます。保存先と受け渡し先を確認してください。\n{destination}", ct);
            EnsureActive(ct);
            if (!confirmed || !exporting || code != recoveryCode) return;
            var request = new ExportPortable(destination, code, PersonalDataExportConfirmed: true);
            try
            {
                var result = await Send(Permission.PortableExportOrImport, (bus, token) => bus.SendAsync(request, token), ct);
                exporting = false;
                recoveryCode = "";
                ShowArchive("移行用ファイル", result);
                await Runtime.Files.OfferOutputActionsAsync(destination, ct);
            }
            finally { await UpdateHistoryAsync(ct); }
        }
        finally { recoveryCode = ""; }
    }

    private void ShowArchive(string name, WorkspaceArchiveResult result)
    {
        filter = 0;
        Status = $"{name}を保存しました。{result.BytesWritten:N0} バイト";
    }

    protected override void Escape()
    {
        if (draft is not null || selected is not null || exporting || checkingCode) Close(Discard);
    }

    protected override void Discard()
    {
        draft = baseline = null;
        pending = null;
        recoveryCode = "";
        customInterval = customRetained = false;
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
