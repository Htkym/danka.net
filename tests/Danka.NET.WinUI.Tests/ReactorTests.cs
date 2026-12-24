using Danka.NET.UI.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Microsoft.UI.Reactor.Advanced.Factories;

namespace Danka.NET.WinUI.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ReactorTests
{
    [TestMethod]
    public Task ClearingTextBeforeTheNextRenderClearsTheDraft() => RunAsync(async window =>
    {
        var typed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Mount(_ => DankaUI.Field("Directory", "保存先", "", value =>
        {
            if (value == "架空台帳") typed.TrySetResult();
            if (typed.Task.IsCompleted && value.Length == 0) cleared.TrySetResult();
        }));
        var box = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "Directory");
        box.Text = "架空台帳";
        await typed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        box.Text = "";
        await cleared.Task.WaitAsync(TimeSpan.FromSeconds(5));
    });

    [TestMethod]
    public Task HistoricalDatePreservesTheOriginalAndRevealsEvidenceOnlyOnDemand() => RunAsync(async window =>
    {
        const string raw = "令和7年1月15日";
        window.Mount(_ => DankaUI.HistoricalDateInput("Death", "没年月日", DateInput.Parse(raw), _ => { }));
        var box = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "Death");
        Assert.AreEqual(raw, box.Text);
        Assert.IsNull(Find(window.NativeWindow.Content, "DeathBasis"));
        var details = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "DeathDetails");
        ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(details).GetPattern(PatternInterface.Invoke)).Invoke();
        await FindAsync<Microsoft.UI.Xaml.Controls.ComboBox>(window, "DeathCalendar");
        Assert.AreEqual(raw, box.Text);
    });

    [TestMethod]
    public Task VirtualGridOpensTheChosenRowByIdentity() => RunAsync(async window =>
    {
        var selected = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rows = Enumerable.Range(1, 500).ToArray();
        window.Mount(_ => DankaUI.RecordTable("Sites", rows, n => n.ToString(), n => selected.TrySetResult(n),
            n => TextBlock(n.ToString()), ("区画", 160, n => n), ("備考", 200, n => n.ToString())).Width(280));
        await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-2");
        await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "Sites-2-Expand");
        var scroll = await FindAsync<Microsoft.UI.Xaml.Controls.ScrollViewer>(window, "Sites");
        scroll.UpdateLayout();
        Assert.IsGreaterThan(0d, scroll.ScrollableWidth);
        Assert.IsNull(Find(window.NativeWindow.Content, "Sites-499"));
        var sort = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-Sort-区画");
        var sortProvider = (IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(sort).GetPattern(PatternInterface.Invoke);
        sortProvider.Invoke();
        await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-Sort-区画", control => AutomationProperties.GetName(control).EndsWith('↑'));
        sortProvider.Invoke();
        var cell = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-499");
        var toggle = await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "Sites-499-Expand");
        Assert.IsTrue(AutomationProperties.GetName(toggle).StartsWith("499", StringComparison.Ordinal));
        ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(cell).GetPattern(PatternInterface.Invoke)).Invoke();
        Assert.AreEqual(499, await selected.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    });

    [TestMethod]
    public Task Win2DCanvasDrawsAfterCreationAndInvalidatesOnNewCamera() => RunAsync(async window =>
    {
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<int>? zoom = null;
        var ready = false;
        window.Mount(ctx =>
        {
            var (scale, setScale) = ctx.UseState(1);
            zoom = setScale;
            var camera = new MapCamera(scale, new(12, 16));
            return Win2DCanvas((drawing, _) =>
            {
                if (!ready) return;
                var p = camera.Screen(20, 30);
                drawing.DrawRectangle(p.X, p.Y, 60, 30, Microsoft.UI.Colors.Red);
                if (p.X == 32) first.TrySetResult();
                if (p.X == 52) second.TrySetResult();
            }, redrawKey: camera, onCreateResources: _ => { ready = true; return Task.CompletedTask; });
        });
        await first.Task.WaitAsync(TimeSpan.FromSeconds(8));
        zoom!(2);
        await second.Task.WaitAsync(TimeSpan.FromSeconds(8));
    });

    private static Task RunAsync(Func<ReactorWindow, Task> test)
    {
        var window = ReactorApp.PrimaryWindow!;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!window.NativeWindow.DispatcherQueue.TryEnqueue(async () =>
        {
            try { await test(window); completion.SetResult(); }
            catch (Exception ex) { completion.SetException(ex); }
        })) throw new InvalidOperationException();
        return completion.Task;
    }

    private static async Task<T> FindAsync<T>(ReactorWindow window, string id, Predicate<T>? matches = null) where T : FrameworkElement
    {
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while (true)
        {
            if (Find(window.NativeWindow.Content, id) is T control && (matches is null || matches(control))) return control;
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void NextFrame(object? sender, object args) => ready.TrySetResult();
            CompositionTarget.Rendering += NextFrame;
            try { await ready.Task.WaitAsync(wait.Token); }
            finally { CompositionTarget.Rendering -= NextFrame; }
        }
    }

    private static DependencyObject? Find(DependencyObject parent, string id)
    {
        if (AutomationProperties.GetAutomationId(parent) == id) return parent;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (Find(VisualTreeHelper.GetChild(parent, i), id) is { } found) return found;
        return null;
    }
}
