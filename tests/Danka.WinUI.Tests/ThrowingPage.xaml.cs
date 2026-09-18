using Microsoft.UI.Xaml.Controls;

namespace Danka_WinUI_Tests;

public sealed partial class ThrowingPage : Page
{
    public ThrowingPage() { InitializeComponent(); throw new InvalidOperationException("Expected view construction failure."); }
}
