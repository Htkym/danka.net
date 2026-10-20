using System.ComponentModel;
using Danka.NET.Application.Ledger;
using Danka.NET.Presentation;
using Danka.NET.Presentation.Burial;
using Danka.NET.Presentation.Deceased;
using Danka.NET.Presentation.Maps;
using Danka.NET.Presentation.Memorial;
using Danka.NET.Presentation.People;
using Danka.NET.Presentation.Protection;
using Danka.NET.Presentation.Security;
using Danka.NET.Presentation.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Danka.NET.UI.WinUI;

public sealed partial class WorkspacePage : Page
{
    private WorkspaceViewModel? _model;
    private bool _syncingNavigation;

    public WorkspaceViewModel ViewModel => (WorkspaceViewModel)DataContext;

    public WorkspacePage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => { Bindings.Update(); AttachViewModel(); };
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => RecordUserActivity()), true);
        AddHandler(PointerWheelChangedEvent, new PointerEventHandler((_, _) => RecordUserActivity()), true);
        AddHandler(KeyDownEvent, new KeyEventHandler((_, _) => RecordUserActivity()), true);
    }

    private void RecordUserActivity() => (DataContext as WorkspaceViewModel)?.RecordActivity();

    public static Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static bool IsAvailable(bool busy) => !busy;
    public static Visibility EditorVisibility(WorkspaceTab tab) => BoolToVisibility(tab.Editor is not null);
    public static Visibility HouseholdVisibility(WorkspaceTab tab) => BoolToVisibility(tab.Editor is null);
    public static Visibility RelatedVisibility(HouseholdDetails? household) => BoolToVisibility(household is not null);
    public static Visibility SetupVisibility(bool workspaceOpen) => BoolToVisibility(!workspaceOpen);
    public static bool IsPrivate(bool workspaceOpen, bool signedIn) => workspaceOpen && signedIn;
    public static bool CanChangeSkipSignIn(bool administrator, bool skip) => administrator || skip;
    public static bool ShowOutsideError(bool hasError, bool workspaceOpen, bool signedIn) => hasError && !IsPrivate(workspaceOpen, signedIn);
    public static string TrashButtonText(bool visible) => visible ? "通常の一覧に戻る" : "ごみ箱を表示";
    public static string DeleteButtonText(HouseholdDetails? household) => household?.IsDeleted == true ? "復元" : "削除";
    public static string DirectoryText(string directory) => string.IsNullOrWhiteSpace(directory) ? "フォルダーが選ばれていません" : directory;
    public static string ArchiveText(string archive) => string.IsNullOrWhiteSpace(archive) ? "アーカイブが選ばれていません" : archive;

    public static string TabGlyph(WorkspaceEditor? editor) => editor switch
    {
        null => "\uE80F",
        PeopleEditor => "\uE77B",
        DeceasedEditor => "\uE82D",
        MemorialEditor => "\uE787",
        BurialEditor => "\uE707",
        MapEditor => "\uE81E",
        ProtectionEditor => "\uEA18",
        DirectorySettingsEditor => "\uE713",
        AdminEditor => "\uE7EF",
        _ => "\uE8A5"
    };

    public static string TabAutomationId(WorkspaceEditor? editor) => editor switch
    {
        null => "NavHouseholds",
        PeopleEditor => "NavPeople",
        DeceasedEditor => "NavDeceased",
        MemorialEditor => "NavMemorial",
        BurialEditor => "NavBurial",
        MapEditor => "NavMap",
        ProtectionEditor => "NavProtection",
        DirectorySettingsEditor => "NavDirectorySettings",
        AdminEditor => "NavAdmin",
        _ => "Nav" + editor.GetType().Name
    };

    private static bool IsFooterTab(WorkspaceEditor? editor) => editor is ProtectionEditor or DirectorySettingsEditor or AdminEditor;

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

    private void AttachViewModel()
    {
        if (ReferenceEquals(_model, DataContext)) return;
        if (_model is not null) _model.PropertyChanged -= OnViewModelPropertyChanged;
        _model = DataContext as WorkspaceViewModel;
        if (_model is not null) _model.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceViewModel.SelectedTab)) SyncNavigationSelection();
    }

    private void OnNavigationLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not NavigationView navigation || DataContext is not WorkspaceViewModel model) return;
        if (navigation.MenuItems.Count == 0)
        {
            var footerIndex = 0;
            foreach (var tab in model.Tabs)
            {
                var item = new NavigationViewItem { Content = tab.Title, Tag = tab, Icon = new FontIcon { Glyph = TabGlyph(tab.Editor) } };
                AutomationProperties.SetAutomationId(item, TabAutomationId(tab.Editor));
                if (IsFooterTab(tab.Editor)) navigation.FooterMenuItems.Insert(footerIndex++, item);
                else navigation.MenuItems.Add(item);
            }
        }
        SyncNavigationSelection();
    }

    private void SyncNavigationSelection()
    {
        if (WorkspaceNavigation is not { } navigation || DataContext is not WorkspaceViewModel model) return;
        var item = navigation.MenuItems.Concat(navigation.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(value => ReferenceEquals(value.Tag, model.SelectedTab));
        if (item is null || ReferenceEquals(navigation.SelectedItem, item)) return;
        _syncingNavigation = true;
        try { navigation.SelectedItem = item; }
        finally { _syncingNavigation = false; }
    }

    private async void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_syncingNavigation || DataContext is not WorkspaceViewModel model || args.SelectedItemContainer?.Tag is not WorkspaceTab tab) return;
        try
        {
            if (await model.SelectTabAsync(tab)) return;
        }
        catch { /* The workspace retains the current section and exposes a safe error. */ }
        SyncNavigationSelection();
    }

    private void OnNavigationItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (AccountItem is { } account && ReferenceEquals(args.InvokedItemContainer, account)) FlyoutBase.ShowAttachedFlyout(account);
    }

    private void OnLockClick(object sender, RoutedEventArgs e) => AccountFlyout?.Hide();

    private void OnPasswordKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || DataContext is not WorkspaceViewModel model) return;
        e.Handled = true;
        CommandInput.Execute(model.SignInCommand);
    }

    private void OnHouseholdQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (DataContext is WorkspaceViewModel model) CommandInput.Execute(model.GetHouseholdsCommand);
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
