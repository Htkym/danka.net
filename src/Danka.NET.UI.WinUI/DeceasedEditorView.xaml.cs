using Danka.NET.Application.Ledger;
using Danka.NET.Presentation.Deceased;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class DeceasedEditorView : UserControl
{
    public DeceasedEditor ViewModel => (DeceasedEditor)DataContext;

    public DeceasedEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => { if (args.NewValue is DeceasedEditor) Bindings.Update(); else Bindings.StopTracking(); };
    }

    public static bool IsAvailable(bool busy) => !busy;
    public static Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static string TrashText(bool visible) => visible ? "通常の一覧に戻る" : "ごみ箱を表示";

    private async void OnDeceasedSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingRecords || sender is not ListView list) return;
        try
        {
            if (await ViewModel.SelectDeceasedAsync(list.SelectedItem as DeceasedDetails)) return;
            list.SelectedItem = ViewModel.SelectedDeceased;
        }
        catch { list.SelectedItem = ViewModel.SelectedDeceased; }
    }

    private void OnHouseholdLinkSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.SelectHouseholdLink(((sender as ListView)?.SelectedItem as DeceasedHouseholdLinkDisplay)?.Input);

    private void OnPersonSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ViewModel.IsReplacingReferenceOptions) ViewModel.SelectPerson((sender as ComboBox)?.SelectedItem as PersonDetails);
    }

    private void OnHouseholdOptionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ViewModel.IsReplacingReferenceOptions) ViewModel.SelectHouseholdOption((sender as ComboBox)?.SelectedItem as HouseholdDetails);
    }

    private void OnRelatedPersonOptionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ViewModel.IsReplacingReferenceOptions) ViewModel.SelectRelatedPersonOption((sender as ComboBox)?.SelectedItem as PersonDetails);
    }

    private void OnRelatedPersonSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.SelectRelatedPerson(((sender as ListView)?.SelectedItem as DeceasedPersonLinkDisplay)?.Input);

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.RefreshCommand);
    private void OnPersonSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.SearchPeopleCommand);
    private void OnHouseholdSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.SearchHouseholdsCommand);
    private void OnRelatedPersonSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.SearchRelatedPeopleCommand);
}
