using Danka.NET.Application.Ledger;
using Danka.NET.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Danka.NET.UI.WinUI;

public sealed partial class WorkspacePage : Page
{
    public WorkspaceViewModel ViewModel => (WorkspaceViewModel)DataContext;

    public WorkspacePage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => RecordUserActivity()), true);
        AddHandler(PointerWheelChangedEvent, new PointerEventHandler((_, _) => RecordUserActivity()), true);
        AddHandler(KeyDownEvent, new KeyEventHandler((_, _) => RecordUserActivity()), true);
    }

    private void RecordUserActivity() => (DataContext as WorkspaceViewModel)?.RecordActivity();

    public static Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static bool IsAvailable(bool busy) => !busy;
    public static Visibility EditorVisibility(WorkspaceEditor? editor) => BoolToVisibility(editor is not null);
    public static Visibility HouseholdVisibility(WorkspaceEditor? editor) => BoolToVisibility(editor is null);
    public static Visibility RelatedVisibility(HouseholdDetails? household) => BoolToVisibility(household is not null);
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

    private void OnDistrictFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is WorkspaceViewModel model && (sender as ComboBox)?.SelectedItem is HouseholdOption option)
        {
            model.SelectDistrictFilter(option);
            model.RecordActivity();
        }
    }

    private void OnCategoryFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is WorkspaceViewModel model && (sender as ComboBox)?.SelectedItem is HouseholdOption option)
        {
            model.SelectCategoryFilter(option);
            model.RecordActivity();
        }
    }

    private void OnClearHouseholdFilters(object sender, RoutedEventArgs e)
    {
        if (DataContext is not WorkspaceViewModel model) return;
        model.SelectDistrictFilter(null); model.SelectCategoryFilter(null); model.RecordActivity();
    }

    private void OnHouseholdDistrictChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not WorkspaceViewModel model || sender is not ComboBox box || box.SelectedItem is not HouseholdOption option) return;
        if (!model.SelectHouseholdDistrict(option)) box.SelectedItem = model.SelectedHouseholdDistrict;
        model.RecordActivity();
    }

    private void OnHouseholdCategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not WorkspaceViewModel model || sender is not ComboBox box || box.SelectedItem is not HouseholdOption option) return;
        if (!model.SelectHouseholdCategory(option)) box.SelectedItem = model.SelectedHouseholdCategory;
        model.RecordActivity();
    }

    private void OnRepresentativePersonChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not WorkspaceViewModel model || sender is not ComboBox box || box.SelectedItem is not HouseholdOption option) return;
        if (!model.SelectRepresentativePerson(option)) box.SelectedItem = model.SelectedRepresentativePerson;
        model.RecordActivity();
    }

    private void OnClearHouseholdDistrict(object sender, RoutedEventArgs e) => (DataContext as WorkspaceViewModel)?.ClearHouseholdDistrict();
    private void OnClearHouseholdCategory(object sender, RoutedEventArgs e) => (DataContext as WorkspaceViewModel)?.ClearHouseholdCategory();
    private void OnClearRepresentativePerson(object sender, RoutedEventArgs e) => (DataContext as WorkspaceViewModel)?.ClearRepresentativePerson();

    private async void OnRefreshHouseholdRelations(object sender, RoutedEventArgs e)
    {
        try { await ViewModel.RefreshHouseholdRelationsAsync(); }
        catch { /* The workspace exposes a privacy-safe error. */ }
    }

    private async void OnLoadMoreHouseholdPeople(object sender, RoutedEventArgs e)
    {
        try { await ViewModel.LoadMoreHouseholdPeopleAsync(); }
        catch { /* The workspace exposes a privacy-safe error. */ }
    }

    private async void OnLoadMoreHouseholdDeceased(object sender, RoutedEventArgs e)
    {
        try { await ViewModel.LoadMoreHouseholdDeceasedAsync(); }
        catch { /* The workspace exposes a privacy-safe error. */ }
    }

    private async void OnLoadMoreHouseholdBurialSpaces(object sender, RoutedEventArgs e)
    {
        try { await ViewModel.LoadMoreHouseholdBurialSpacesAsync(); }
        catch { /* The workspace exposes a privacy-safe error. */ }
    }

    private async void OnOpenHouseholdPerson(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id }) return;
        try { await ViewModel.OpenHouseholdPersonAsync(id); }
        catch { /* The workspace retains the current section and exposes a privacy-safe error. */ }
    }

    private async void OnOpenHouseholdDeceased(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id }) return;
        try { await ViewModel.OpenHouseholdDeceasedAsync(id); }
        catch { /* The workspace retains the current section and exposes a privacy-safe error. */ }
    }

    private async void OnOpenHouseholdBurialSpace(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id }) return;
        try { await ViewModel.OpenHouseholdBurialSpaceAsync(id); }
        catch { /* The workspace retains the current section and exposes a privacy-safe error. */ }
    }

    private void OnInputChanged(object sender, RoutedEventArgs e) => (DataContext as WorkspaceViewModel)?.RecordActivity();
    private void OnPasswordChanged(object sender, RoutedEventArgs e) => (DataContext as WorkspaceViewModel)?.RecordActivity();
    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => (DataContext as WorkspaceViewModel)?.RecordActivity();
}
