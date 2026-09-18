using Danka.Application;
using Danka.Presentation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace Danka.UI.WinUI;

public partial class App : Microsoft.UI.Xaml.Application
{
    private Window? _window;
    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var services = new ServiceCollection();
        services.AddDankaApplication();
        services.AddTransient<ShellViewModel>();
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var scope = provider.CreateAsyncScope();
        var viewModel = scope.ServiceProvider.GetRequiredService<ShellViewModel>();
        _window = new MainWindow(viewModel);
        _window.Closed += async (_, _) =>
        {
            viewModel.RefreshCommand.Cancel();
            try { await viewModel.RefreshCommand.ExecutionTask; }
            catch (Exception) { /* The command and ViewModel retain the reported failure. */ }
            await scope.DisposeAsync();
            await provider.DisposeAsync();
        };
        _window.Activate();
    }
}
