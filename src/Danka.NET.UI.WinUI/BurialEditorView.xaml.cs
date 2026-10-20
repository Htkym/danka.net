using Danka.NET.Application.Burial;
using Danka.NET.Application.Maps;
using Danka.NET.Presentation.Burial;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class BurialEditorView : UserControl
{
    public BurialEditor ViewModel => (BurialEditor)DataContext;

    public BurialEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => { if (args.NewValue is BurialEditor) Bindings.Update(); else Bindings.StopTracking(); };
    }

    public static bool IsAvailable(bool busy) => !busy;
    public static Visibility DraftVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility AdminVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static string TrashText(bool visible) => visible ? "通常の一覧に戻る" : "ごみ箱を表示";
    public static string PageText(int page) => $"{page} ページ";
    public static string DeleteText(BurialSpaceDetails? value) => value?.IsDeleted == true ? "復元" : "削除";

    private async void OnSiteSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingSelection || sender is not ListView list) return;
        try { if (!await ViewModel.SelectSiteAsync(list.SelectedItem as BurialSiteDetails)) list.SelectedItem = ViewModel.SelectedSite; }
        catch { list.SelectedItem = ViewModel.SelectedSite; }
    }

    private async void OnLocationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingSelection || sender is not ListView list) return;
        try { if (!await ViewModel.SelectLocationAsync(list.SelectedItem as LocationDetails)) list.SelectedItem = ViewModel.SelectedLocation; }
        catch { list.SelectedItem = ViewModel.SelectedLocation; }
    }

    private async void OnSpaceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingSelection || sender is not ListView list) return;
        try { if (!await ViewModel.SelectSpaceAsync(list.SelectedItem as BurialSpaceDetails)) list.SelectedItem = ViewModel.SelectedSpace; }
        catch { list.SelectedItem = ViewModel.SelectedSpace; }
    }

    private void OnPublishedMapSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is BurialEditor editor && sender is ListView list)
            editor.SelectPublishedMapTarget(list.SelectedItem as PublishedMapTarget);
    }

    private async void OnRightSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingSelection || sender is not ListView list) return;
        try { if (!await ViewModel.SelectRightAsync(list.SelectedItem as BurialRightDisplay)) list.SelectedItem = ViewModel.SelectedRight; }
        catch { list.SelectedItem = ViewModel.SelectedRight; }
    }

    private async void OnIntermentSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingSelection || sender is not ListView list) return;
        try { if (!await ViewModel.SelectIntermentAsync(list.SelectedItem as IntermentDisplay)) list.SelectedItem = ViewModel.SelectedInterment; }
        catch { list.SelectedItem = ViewModel.SelectedInterment; }
    }

    private void OnSpaceSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.SearchSpacesCommand);
    private void OnHouseholdSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.SearchHouseholdsCommand);
    private void OnPersonSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.SearchPeopleCommand);
    private void OnDeceasedSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.SearchDeceasedCommand);
}
