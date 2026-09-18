using Danka.NET.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class MainPage : Page
{
    public ShellViewModel ViewModel => (ShellViewModel)DataContext;
    public MainPage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try { await ViewModel.RefreshCommand.ExecuteAsync(); }
        catch (Exception) { /* The ViewModel exposes a privacy-safe message; the command tracks the fault. */ }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.RefreshCommand.Cancel();
}
