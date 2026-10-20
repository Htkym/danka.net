using Danka.NET.Application;
using Danka.NET.Infrastructure;
using Danka.NET.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Zen.Mvvm;
using Zen.Mvvm.WinUI;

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
        services.AddSingleton<Danka.NET.Application.Assets.IMapImageCodec, MapImageCodec>();
        MainWindow? window = null;
        services.AddSingleton<IDispatcher>(new DispatcherQueueDispatcher(DispatcherQueue.GetForCurrentThread()));
        var interaction = new WorkspaceInteraction(() => window?.Content?.XamlRoot,
            () => window is null ? throw new InvalidOperationException("Window is unavailable.") : WinRT.Interop.WindowNative.GetWindowHandle(window));
        services.AddSingleton<IWorkspaceInteraction>(interaction);
        services.AddSingleton<IWorkspaceFileInteraction>(new WorkspaceFileInteraction(
            () => window is null ? throw new InvalidOperationException("Window is unavailable.") : WinRT.Interop.WindowNative.GetWindowHandle(window), interaction));
        services.AddSingleton<IAppPreferences>(new LocalAppPreferences());
        services.AddScoped<WorkspaceViewModel>();
        services.AddScoped<WorkspaceEditor, Danka.NET.Presentation.People.PeopleEditor>();
        services.AddScoped<WorkspaceEditor, Danka.NET.Presentation.Deceased.DeceasedEditor>();
        services.AddScoped<WorkspaceEditor, Danka.NET.Presentation.Memorial.MemorialEditor>();
        services.AddScoped<WorkspaceEditor, Danka.NET.Presentation.Burial.BurialEditor>();
        services.AddScoped<WorkspaceEditor, Danka.NET.Presentation.Maps.MapEditor>();
        services.AddScoped<WorkspaceEditor, Danka.NET.Presentation.Protection.ProtectionEditor>();
        services.AddScoped<WorkspaceEditor, Danka.NET.Presentation.Settings.DirectorySettingsEditor>();
        services.AddScoped<WorkspaceEditor, Danka.NET.Presentation.Security.AdminEditor>();
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        window = new MainWindow(provider);
        _window = window;
        window.Activate();
        await window.InitializeAsync();
    }
}
