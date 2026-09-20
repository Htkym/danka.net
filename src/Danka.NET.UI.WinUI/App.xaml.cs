using Danka.NET.Application;
using Danka.NET.Infrastructure;
using Danka.NET.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

public partial class App : Microsoft.UI.Xaml.Application
{
    private Window? _window;
    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var services = new ServiceCollection();
        services.AddDankaApplication();
        services.AddDankaLocalWorkspace();
        services.AddScoped<ShellViewModel>();
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var window = new MainWindow(provider);
        _window = window;
        window.Activate();
        await window.InitializeAsync();
    }
}
