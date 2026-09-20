using Danka.NET.Application.Ledger;
using Danka.NET.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class WorkspacePage : Page
{
    public WorkspaceViewModel ViewModel => (WorkspaceViewModel)DataContext;

    public WorkspacePage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    public static Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static bool IsAvailable(bool busy) => !busy;
    public static Visibility EditorVisibility(WorkspaceEditor? editor) => BoolToVisibility(editor is not null);
    public static Visibility HouseholdVisibility(WorkspaceEditor? editor) => BoolToVisibility(editor is null);
    public static Visibility SetupVisibility(bool workspaceOpen) => BoolToVisibility(!workspaceOpen);
    public static Visibility SignInVisibility(bool workspaceOpen, bool signedIn) => BoolToVisibility(workspaceOpen && !signedIn);
    public static bool IsPrivate(bool workspaceOpen, bool signedIn) => workspaceOpen && signedIn;
    public static Visibility PrivateVisibility(bool workspaceOpen, bool signedIn) => BoolToVisibility(IsPrivate(workspaceOpen, signedIn));
    public static string TrashButtonText(bool visible) => visible ? "通常の一覧" : "ごみ箱";
    public static string DeleteButtonText(HouseholdDetails? household) => household?.IsDeleted == true ? "復元" : "削除";

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try { await ViewModel.ActivateAsync(); }
        catch { /* The view model exposes a privacy-safe message when an operation fails. */ }
    }

    private async void OnUnloaded(object sender, RoutedEventArgs e)
    {
        try { await ViewModel.DeactivateAsync(); }
        catch { /* The navigation host will keep the screen alive until all tracked work finishes. */ }
    }

    private async void OnHouseholdSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingHouseholds) return;
        try
        {
            if (sender is not ListView list || await ViewModel.SelectHouseholdAsync(list.SelectedItem as HouseholdDetails)) return;
            list.SelectedItem = ViewModel.SelectedHousehold;
        }
        catch { if (sender is ListView list) list.SelectedItem = ViewModel.SelectedHousehold; }
    }

    private async void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not WorkspaceViewModel model || sender is not ComboBox tabs) return;
        try
        {
            if (await model.SelectTabAsync(tabs.SelectedItem as WorkspaceTab)) return;
        }
        catch { /* The workspace retains the current section and exposes a safe error. */ }
        tabs.SelectedItem = model.SelectedTab;
    }

    private void OnInputChanged(object sender, RoutedEventArgs e) => (DataContext as WorkspaceViewModel)?.RecordActivity();
    private void OnPasswordChanged(object sender, RoutedEventArgs e) => (DataContext as WorkspaceViewModel)?.RecordActivity();
    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => (DataContext as WorkspaceViewModel)?.RecordActivity();
}
