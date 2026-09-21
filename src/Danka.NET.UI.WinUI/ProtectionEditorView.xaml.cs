using Danka.NET.Presentation.Protection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

public sealed partial class ProtectionEditorView : UserControl
{
    public ProtectionEditor ViewModel => (ProtectionEditor)DataContext;

    public ProtectionEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    public static bool IsAvailable(bool busy) => !busy;
    private void OnPasswordChanged(object sender, RoutedEventArgs args) => (DataContext as ProtectionEditor)?.RecordActivity();
}
