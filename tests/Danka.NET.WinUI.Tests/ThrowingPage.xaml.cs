using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.WinUI.Tests;

public sealed partial class ThrowingPage : Page
{
    public ThrowingPage() { InitializeComponent(); throw new InvalidOperationException("Expected view construction failure."); }
}
