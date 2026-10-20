using Danka.NET.Presentation.Protection;
using Danka.NET.Domain.Records;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

public sealed partial class ProtectionEditorView : UserControl
{
    public ProtectionEditor ViewModel => (ProtectionEditor)DataContext;

    public ProtectionEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => { if (args.NewValue is ProtectionEditor) Bindings.Update(); else Bindings.StopTracking(); };
    }

    public static bool IsAvailable(bool busy) => !busy;
    public static Visibility MaintenanceVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility NonAdminVisibility(bool administrator) => administrator ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility TextVisibility(string value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
    public static string FormatContentSequence(long sequence) => $"現在の入力内容連番: {sequence:N0}";
    public static string FormatSequence(long sequence) => sequence.ToString("N0");
    public static string FormatRun(MaintenanceKind kind, MaintenanceTrigger trigger, MaintenanceStatus status) =>
        $"{FormatKind(kind)} / {FormatTrigger(trigger)} / {FormatStatus(status)}";
    public static string FormatRunTime(DateTimeOffset startedAtUtc, DateTimeOffset? finishedAtUtc) =>
        $"開始: {startedAtUtc.LocalDateTime:yyyy/MM/dd HH:mm}\n終了: {(finishedAtUtc is { } finished ? finished.LocalDateTime.ToString("yyyy/MM/dd HH:mm") : "-")}";
    public static string FormatOutputReference(MaintenanceKind kind, MaintenanceTrigger trigger, MaintenanceStatus status, string? outputReference)
    {
        if (status == MaintenanceStatus.Succeeded && kind == MaintenanceKind.Backup && trigger != MaintenanceTrigger.Manual && outputReference is null)
            return "自動バックアップの世代は整理済みです。";
        return string.IsNullOrWhiteSpace(outputReference) ? "出力参照はありません。" : outputReference;
    }
    public static string FormatError(string? errorCode) => string.IsNullOrWhiteSpace(errorCode) ? string.Empty : $"エラー: {errorCode}";
    private void OnPasswordChanged(object sender, RoutedEventArgs args) => (DataContext as ProtectionEditor)?.RecordActivity();
    private void OnInputChanged(object sender, TextChangedEventArgs args) => (DataContext as ProtectionEditor)?.RecordActivity();
    private void OnNumberBoxValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => (DataContext as ProtectionEditor)?.RecordActivity();

    private static string FormatKind(MaintenanceKind value) => value switch
    {
        MaintenanceKind.Backup => "バックアップ",
        MaintenanceKind.Restore => "復旧",
        MaintenanceKind.PortableExport => "可搬形式の出力",
        MaintenanceKind.PortableImport => "可搬形式の取込",
        _ => value.ToString()
    };
    private static string FormatTrigger(MaintenanceTrigger value) => value switch
    {
        MaintenanceTrigger.Manual => "手動",
        MaintenanceTrigger.Scheduled => "スケジュール",
        MaintenanceTrigger.Startup => "起動時",
        _ => value.ToString()
    };
    private static string FormatStatus(MaintenanceStatus value) => value switch
    {
        MaintenanceStatus.Running => "実行中",
        MaintenanceStatus.Succeeded => "成功",
        MaintenanceStatus.Failed => "失敗",
        MaintenanceStatus.Interrupted => "中断",
        _ => value.ToString()
    };
}
