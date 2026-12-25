global using Microsoft.UI.Reactor;
global using Microsoft.UI.Reactor.Controls;
global using Microsoft.UI.Reactor.Core;
global using static Microsoft.UI.Reactor.Factories;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;

namespace Danka.NET.WinUI.Tests;

internal static class Program
{
    [STAThread]
    public static void Main()
    {
        Environment.SetEnvironmentVariable("TESTINGPLATFORM_TELEMETRY_OPTOUT", "1");
        ReactorApp.WindowOpened += Start;
        ReactorApp.Run("Danka.NET.WinUI.Tests", _ => Grid([GridSize.Star()], [GridSize.Star()]));
    }

    private static void Start(object? sender, ReactorWindow window)
    {
        ReactorApp.WindowOpened -= Start;
        var dispatcher = window.NativeWindow.DispatcherQueue;
        UITestMethodAttribute.DispatcherQueue = dispatcher;
        dispatcher.TryEnqueue(async () =>
        {
            var result = await MicrosoftTestingPlatformApplication.RunAsync(Environment.GetCommandLineArgs()[1..]);
            ReactorApp.Exit(result);
        });
    }
}
