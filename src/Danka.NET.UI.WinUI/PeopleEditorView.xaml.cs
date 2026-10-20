using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Danka.NET.Presentation.People;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class PeopleEditorView : UserControl
{
    public PeopleEditor ViewModel => (PeopleEditor)DataContext;
    public Array AliasKinds { get; } = Enum.GetValues<AliasKind>();

    public PeopleEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => { if (args.NewValue is PeopleEditor) Bindings.Update(); else Bindings.StopTracking(); };
    }

    public static bool IsAvailable(bool busy) => !busy;
    public static Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static string TrashText(bool visible) => visible ? "通常の一覧に戻る" : "ごみ箱を表示";

    private async void OnPersonSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingPeople || sender is not ListView list) return;
        try
        {
            if (await ViewModel.SelectPersonAsync(list.SelectedItem as PersonDetails)) return;
            list.SelectedItem = ViewModel.SelectedPerson;
        }
        catch { list.SelectedItem = ViewModel.SelectedPerson; }
    }

    private void OnAliasSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.SelectAlias((sender as ListView)?.SelectedItem as SearchAliasInput);

    private void OnHouseholdLinkSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.SelectHouseholdLink(((sender as ListView)?.SelectedItem as HouseholdLinkDisplay)?.Input);

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.RefreshCommand);
    private void OnHouseholdSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => CommandInput.Execute(ViewModel.SearchHouseholdsCommand);
}
