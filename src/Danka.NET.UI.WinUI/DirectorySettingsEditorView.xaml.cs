using Danka.NET.Domain.Records;
using Danka.NET.Presentation.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class DirectorySettingsEditorView : UserControl
{
    public DirectorySettingsEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) => { if (args.NewValue is DirectorySettingsEditor) Bindings.Update(); else Bindings.StopTracking(); };
    }

    public DirectorySettingsEditor ViewModel => (DirectorySettingsEditor)DataContext;
    public static bool IsAvailable(bool busy) => !busy;
    public static Visibility AdminVisibility(bool administrator) => administrator ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility NonAdminVisibility(bool administrator) => administrator ? Visibility.Collapsed : Visibility.Visible;
    public static string LookupText(LookupKind kind, string code, bool active) => $"{(kind == LookupKind.District ? "地区" : "区分")} / {code} / {(active ? "有効" : "無効")}";
    public static string LookupKindText(LookupKind kind) => kind == LookupKind.District ? "種類: 地区" : "種類: 区分";

    private void OnInputChanged(object sender, TextChangedEventArgs e) => (DataContext as DirectorySettingsEditor)?.RecordActivity();
    private void OnNumberBoxValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => (DataContext as DirectorySettingsEditor)?.RecordActivity();
    private void OnLookupActiveToggled(object sender, RoutedEventArgs e) => (DataContext as DirectorySettingsEditor)?.RecordActivity();

    private async void OnLookupSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel.IsApplyingLookupSelection || sender is not ListView list) return;
        try { if (await ViewModel.SelectLookupAsync(list.SelectedItem as Danka.NET.Application.Settings.LookupOption)) return; }
        catch { }
        list.SelectedItem = ViewModel.SelectedLookup;
    }
}
