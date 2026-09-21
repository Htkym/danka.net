using System.Runtime.InteropServices;
using Danka.NET.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using Zen.Mvvm;
using Zen.Mvvm.WinUI;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.UI.WinUI;

public sealed partial class MainWindow : Window
{
    private readonly ServiceProvider _services;
    private readonly FrameNavigationHost _host;
    private readonly NavigationService _navigation;
    private readonly NavigationRoute<WorkspaceViewModel, object?> _home;
    private bool _closing, _closed;
    private CancellationTokenSource? _backupCancellation;
    private Task? _backupTask;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    public MainWindow(ServiceProvider services)
    {
        _services = services;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");
        var scale = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;
        AppWindow.Resize(new SizeInt32((int)(1120 * scale), (int)(760 * scale)));
        _host = new FrameNavigationHost(RootFrame);
        _navigation = new NavigationService(_host);
        _home = ScreenRegistration.Create<WorkspacePage, WorkspaceViewModel, object?>(services.GetRequiredService<IServiceScopeFactory>());
        AppWindow.Closing += OnClosing;
    }

    public async Task InitializeAsync()
    {
        var result = await _navigation.NavigateAsync(_home, null);
        if (result.Status != NavigationStatus.Succeeded)
            RootFrame.Content = new TextBlock { Text = "画面を開けませんでした。アプリを終了して、もう一度起動してください。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(32) };
        else StartBackupLoop();
    }

    private async void OnClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_closed) return;
        args.Cancel = true;
        if (_closing) return;
        _closing = true;
        try
        {
            if (_navigation.CurrentEntry?.ViewModel is IScreen screen && !await screen.CanLeaveAsync())
            {
                _closing = false;
                return;
            }
            _backupCancellation?.Cancel();
            if (_backupTask is not null) await _backupTask;
            await _navigation.DisposeAsync();
            _host.Dispose();
            await _services.DisposeAsync();
            _backupCancellation?.Dispose();
            _closed = true;
            Close();
        }
        catch
        {
            _closing = false;
            // Keep the current page and its unsaved input when closing is rejected or fails.
            try
            {
                await new ContentDialog
                {
                    XamlRoot = RootFrame.XamlRoot, Title = "終了できませんでした",
                    Content = "入力と処理の状態を確認して、もう一度終了操作をしてください。", CloseButtonText = "閉じる"
                }.ShowAsync();
            }
            catch { /* A window that is already departing may no longer show a dialog. */ }
            if (!_closed && _backupTask?.IsCompleted == true) StartBackupLoop();
        }
    }

    private void StartBackupLoop()
    {
        _backupCancellation?.Dispose();
        _backupCancellation = new();
        _backupTask = MonitorBackupsAsync(_backupCancellation.Token);
    }

    private async Task MonitorBackupsAsync(CancellationToken token)
    {
        await using var scope = _services.CreateAsyncScope();
        var application = scope.ServiceProvider.GetRequiredService<IZendiator>();
        var clock = _services.GetRequiredService<TimeProvider>();
        var trigger = MaintenanceTrigger.Startup;
        try
        {
            while (true)
            {
                AutomaticBackupResult result;
                try { result = await Task.Run(async () => await application.SendAsync(new RunDueBackup(trigger), token).ConfigureAwait(false), token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch { result = new(AutomaticBackupState.Failed, ErrorCode: "AUTO_BACKUP_FAILED"); }
                if (_closed) return;
                var success = result.LastSuccessfulAtUtc is { } at ? $" 最終成功: {at.ToLocalTime():yyyy-MM-dd HH:mm}" : " 成功した記録はまだありません。";
                BackupStatus.Severity = result.State == AutomaticBackupState.Failed || result.ErrorCode is not null ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
                BackupStatus.Message = (result.State switch
                {
                    AutomaticBackupState.WorkspaceClosed => "保存先を開くと実行状態を確認します。",
                    AutomaticBackupState.NotConfigured => "保存先は未設定です。管理者が「保護と持ち出し」で設定できます。",
                    AutomaticBackupState.Running => "保全処理を実行しています。",
                    AutomaticBackupState.Failed => "保存できませんでした。保存先と空き容量を確認してください。",
                    AutomaticBackupState.Succeeded when result.ErrorCode is not null => "保存は完了しましたが、保持世代の整理を確認してください。",
                    AutomaticBackupState.Succeeded => "設定した保存先へ保存しました。",
                    _ when result.ErrorCode is not null => "前回の保全処理で問題がありました。設定間隔の後に再試行します。",
                    _ => "設定間隔に従って実行します。"
                }) + (result.State == AutomaticBackupState.WorkspaceClosed ? "" : success);
                if (result.State != AutomaticBackupState.WorkspaceClosed) trigger = MaintenanceTrigger.Scheduled;
                await Task.Delay(result.State == AutomaticBackupState.WorkspaceClosed ? TimeSpan.FromSeconds(2) : TimeSpan.FromMinutes(1), clock, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
