using System.Runtime.InteropServices;
using Danka.NET.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using Zen.Mvvm;
using Zen.Mvvm.WinUI;

namespace Danka.NET.UI.WinUI;

public sealed partial class MainWindow : Window
{
    private readonly ServiceProvider _services;
    private readonly FrameNavigationHost _host;
    private readonly NavigationService _navigation;
    private readonly NavigationRoute<ShellViewModel, object?> _home;
    private bool _closing, _closed;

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
        _home = ScreenRegistration.Create<MainPage, ShellViewModel, object?>(services.GetRequiredService<IServiceScopeFactory>());
        AppWindow.Closing += OnClosing;
    }

    public async Task InitializeAsync()
    {
        var result = await _navigation.NavigateAsync(_home, null);
        if (result.Status != NavigationStatus.Succeeded)
            RootFrame.Content = new TextBlock { Text = "画面を開けませんでした。アプリを終了して、もう一度起動してください。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(32) };
    }

    private async void OnClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_closed) return;
        args.Cancel = true;
        if (_closing) return;
        _closing = true;
        try
        {
            await _navigation.DisposeAsync();
            _host.Dispose();
            await _services.DisposeAsync();
            _closed = true;
            Close();
        }
        catch
        {
            _closing = false;
            RootFrame.Content = new TextBlock { Text = "処理の終了を確認できませんでした。もう一度終了操作をしてください。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(32) };
        }
    }
}
