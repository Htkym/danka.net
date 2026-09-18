using System.Runtime.InteropServices;
using Danka.Presentation;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Danka.UI.WinUI;

public sealed partial class MainWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    public MainWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");
        var scale = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;
        AppWindow.Resize(new SizeInt32((int)(1120 * scale), (int)(760 * scale)));
        RootFrame.Navigate(typeof(MainPage), viewModel);
    }
}
