using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;

namespace Danka.NET.WinUI.Tests;

public partial class UnitTestApp : Microsoft.UI.Xaml.Application
{
    public static UnitTestAppWindow TestWindow { get; private set; } = null!;
    public UnitTestApp() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        TestWindow = new UnitTestAppWindow();
        TestWindow.Activate();
        UITestMethodAttribute.DispatcherQueue = TestWindow.DispatcherQueue;
        Environment.SetEnvironmentVariable("TESTINGPLATFORM_TELEMETRY_OPTOUT", "1");
        Environment.ExitCode = await MicrosoftTestingPlatformApplication.RunAsync(Environment.GetCommandLineArgs()[1..]);
        TestWindow.Close();
        Exit();
    }
}
