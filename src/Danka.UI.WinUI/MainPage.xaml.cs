using Danka.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Danka.UI.WinUI;

public sealed partial class MainPage : Page
{
    public ShellViewModel ViewModel { get; private set; } = null!;
    public MainPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel = (ShellViewModel)e.Parameter;
        Bindings.Update();
        base.OnNavigatedTo(e);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try { await ViewModel.RefreshCommand.ExecuteAsync(); }
        catch (Exception) { /* The ViewModel exposes a privacy-safe message; the command tracks the fault. */ }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.RefreshCommand.Cancel();
}
