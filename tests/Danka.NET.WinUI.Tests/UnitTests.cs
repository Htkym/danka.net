using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zen.Mvvm;
using Zen.Mvvm.WinUI;

namespace Danka.NET.WinUI.Tests;

[TestClass]
[DoNotParallelize]
public sealed class AdapterTests
{
    public TestContext TestContext { get; set; } = null!;
    public static string ResultsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Danka.NET.WinUI.Tests", "results.jsonl");

    [AssemblyInitialize]
    public static void Initialize(TestContext context)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ResultsPath)!);
        File.WriteAllText(ResultsPath, string.Empty);
    }

    [TestCleanup]
    public void RecordResult() => File.AppendAllText(ResultsPath, JsonSerializer.Serialize(new { TestContext.TestName, Outcome = TestContext.CurrentTestOutcome.ToString(), Utc = DateTimeOffset.UtcNow }) + Environment.NewLine);

    [TestMethod]
    public async Task DispatcherMarshalsAndPropagatesExceptions()
    {
        var dispatcher = new DispatcherQueueDispatcher(UnitTestApp.TestWindow.DispatcherQueue);
        Assert.IsTrue(await dispatcher.InvokeAsync(() => Task.FromResult(UnitTestApp.TestWindow.DispatcherQueue.HasThreadAccess)));
        try { await dispatcher.InvokeAsync(() => Task.FromException(new InvalidOperationException("expected"))); Assert.Fail(); }
        catch (InvalidOperationException) { }
    }

    [TestMethod]
    public async Task FrameHistoryReusesViewModelAndRejectedNavigationKeepsCurrent()
    {
        await OnUi(async () =>
        {
            var frame = CreateFrame();
            var services = new ServiceCollection(); services.AddScoped<TestScreen>();
            await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            using var host = new FrameNavigationHost(frame);
            await using var navigation = new NavigationService(host);
            var route = ScreenRegistration.Create<TestPage, TestScreen, int>(provider.GetRequiredService<IServiceScopeFactory>());
            var first = await navigation.NavigateAsync(route, 1);
            Assert.AreEqual(NavigationStatus.Succeeded, first.Status);
            Assert.AreSame(first.ViewModel, ((Page)frame.Content).DataContext);
            first.ViewModel!.Draft = "keep this unsaved value";
            first.ViewModel.AllowLeave = false;
            var rejected = await navigation.NavigateAsync(route, 2);
            Assert.AreEqual(NavigationStatus.Rejected, rejected.Status);
            Assert.AreSame(first.ViewModel, ((Page)frame.Content).DataContext);
            Assert.IsFalse(frame.CanGoBack);
            first.ViewModel.AllowLeave = true;
            var second = await navigation.NavigateAsync(route, 2);
            Assert.AreEqual(NavigationStatus.Succeeded, second.Status);
            Assert.IsTrue(frame.CanGoBack);
            var back = await navigation.GoBackAsync();
            Assert.AreEqual(NavigationStatus.Succeeded, back.Status);
            Assert.AreSame(first.ViewModel, ((Page)frame.Content).DataContext);
            Assert.AreEqual("keep this unsaved value", first.ViewModel.Draft);
            Assert.AreEqual(2, first.ViewModel.Activations);
            Assert.AreEqual(NavigationStatus.Succeeded, (await navigation.GoForwardAsync()).Status);
            Assert.AreSame(second.ViewModel, ((Page)frame.Content).DataContext);
        });
    }

    [TestMethod]
    public async Task FrameConstructionFailureRestoresVisibleStateAndHistory()
    {
        await OnUi(async () =>
        {
            var frame = CreateFrame(); var services = new ServiceCollection(); services.AddScoped<TestScreen>();
            await using var provider = services.BuildServiceProvider();
            using var host = new FrameNavigationHost(frame); await using var navigation = new NavigationService(host);
            var scopes = provider.GetRequiredService<IServiceScopeFactory>();
            var first = await navigation.NavigateAsync(ScreenRegistration.Create<TestPage, TestScreen, int>(scopes), 1);
            var result = await navigation.NavigateAsync(ScreenRegistration.Create<ThrowingPage, TestScreen, int>(scopes), 2);
            Assert.AreEqual(NavigationStatus.Failed, result.Status);
            Assert.AreSame(first.ViewModel, navigation.CurrentEntry!.ViewModel);
            Assert.AreSame(first.ViewModel, ((Page)frame.Content).DataContext);
            Assert.IsFalse(frame.CanGoBack);
            Assert.IsFalse(navigation.CanGoBack);
            Assert.IsTrue(first.ViewModel!.IsActive);
        });
    }

    [TestMethod]
    public async Task DialogCancellationWaitsForCloseAndSerializesAcrossServiceTypes()
    {
        await OnUi(async () =>
        {
            var root = UnitTestApp.TestWindow.Root.XamlRoot;
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var created = 0; var active = 0; var maximum = 0;
            ContentDialog CreateDialog(bool autoClose)
            {
                created++;
                var dialog = new ContentDialog { Title = "ダイアログ検証", Content = "自動試験中", CloseButtonText = "閉じる" };
                dialog.Opened += async (_, _) =>
                {
                    maximum = Math.Max(maximum, ++active);
                    opened.TrySetResult();
                    if (autoClose) { await Task.Delay(30); dialog.Hide(); }
                };
                dialog.Closed += (_, _) => active--;
                return dialog;
            }
            var one = new ContentDialogService<int, string>(root, _ => CreateDialog(false), (_, value) => value.ToString());
            var two = new ContentDialogService<string, int>(root, _ => CreateDialog(true), (_, _) => 42);
            using var cancellation = new CancellationTokenSource();
            var first = one.ShowAsync(1, cancellation.Token);
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var second = two.ShowAsync("second");
            await Task.Delay(30); Assert.AreEqual(1, created);
            cancellation.Cancel();
            Assert.AreEqual(DialogStatus.Cancelled, (await first).Status);
            var result = await second.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(DialogStatus.Completed, result.Status); Assert.AreEqual(42, result.Value);
            Assert.AreEqual(1, maximum); Assert.AreEqual(0, active);
            using var alreadyCancelled = new CancellationTokenSource(); alreadyCancelled.Cancel();
            Assert.AreEqual(DialogStatus.Cancelled, (await one.ShowAsync(1, alreadyCancelled.Token)).Status);
            Assert.AreEqual(2, created);
            var failing = new ContentDialogService<int, string>(root, _ => throw new InvalidOperationException("expected"), (_, _) => "");
            Assert.AreEqual(DialogStatus.Failed, (await failing.ShowAsync(1)).Status);
        });
    }

    [TestMethod]
    public async Task DialogCompletionKeepsItsResultWhenCancellationArrivesBeforeContinuation()
    {
        await OnUi(async () =>
        {
            using var cancellation = new CancellationTokenSource();
            var service = new ContentDialogService<int, int>(UnitTestApp.TestWindow.Root.XamlRoot, _ =>
            {
                var dialog = new ContentDialog { Title = "完了と取消の競合", CloseButtonText = "閉じる" };
                dialog.Opened += (_, _) => dialog.Hide();
                return dialog;
            }, (_, _) => 42);
            var held = new HeldContinuationContext();
            var previous = SynchronizationContext.Current;
            Task<DialogResult<int>> operation;
            try
            {
                SynchronizationContext.SetSynchronizationContext(held);
                operation = service.ShowAsync(1, cancellation.Token);
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            await held.Posted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            held.Resume();
            var result = await operation.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(DialogStatus.Completed, result.Status);
            Assert.AreEqual(42, result.Value);
        });
    }

    private sealed class HeldContinuationContext : SynchronizationContext
    {
        private readonly Queue<Action> _callbacks = new();
        public TaskCompletionSource Posted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Post(SendOrPostCallback callback, object? state)
        {
            lock (_callbacks) _callbacks.Enqueue(() => callback(state));
            Posted.TrySetResult();
        }
        public void Resume()
        {
            while (true)
            {
                Action callback;
                lock (_callbacks) { if (!_callbacks.TryDequeue(out callback!)) return; }
                callback();
            }
        }
    }

    private static async Task OnUi(Func<Task> action)
    {
        var dispatcher = new DispatcherQueueDispatcher(UnitTestApp.TestWindow.DispatcherQueue);
        await dispatcher.InvokeAsync(async () =>
        {
            var root = UnitTestApp.TestWindow.Root;
            if (!root.IsLoaded)
            {
                var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                RoutedEventHandler? handler = null;
                handler = (_, _) => { root.Loaded -= handler; loaded.TrySetResult(); };
                root.Loaded += handler;
                await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            await action();
        });
    }

    private static Frame CreateFrame()
    {
        var root = UnitTestApp.TestWindow.Root;
        root.Children.Clear(); var frame = new Frame(); root.Children.Add(frame); return frame;
    }

    public sealed class TestScreen : Screen, INavigationAware<int>
    {
        public bool AllowLeave { get; set; } = true;
        public string Draft { get; set; } = string.Empty;
        public int Activations { get; private set; }
        public ValueTask PrepareAsync(int argument, CancellationToken cancellationToken) { Draft = argument.ToString(); return ValueTask.CompletedTask; }
        public override ValueTask<bool> CanLeaveAsync(CancellationToken cancellationToken = default) => new(AllowLeave);
        protected override ValueTask OnActivatedAsync(ActivationScope scope, CancellationToken cancellationToken) { Activations++; return ValueTask.CompletedTask; }
    }
}
