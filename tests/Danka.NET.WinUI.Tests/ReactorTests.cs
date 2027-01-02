using Danka.NET.UI.WinUI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Reactor.Advanced.Win2D;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Runtime.CompilerServices;
using static Microsoft.UI.Reactor.Advanced.Factories;

namespace Danka.NET.WinUI.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ReactorTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public Task AdjacentNameFieldsKeepSeparateReadingsAndDrafts() => RunAsync(async window =>
    {
        string name = "", dharma = "";
        string? reading = null, phonetic = null;
        window.Mount(_ =>
        {
            var left = DankaUI.NameInputs("Person", "氏名", name, text => name = text, reading, f => reading = f(reading), true);
            var right = DankaUI.NameInputs("Dharma", "戒名・法名", dharma, text => dharma = text, phonetic, f => phonetic = f(phonetic), true);
            return DankaUI.Pair(VStack(6, left.Name, left.Reading), VStack(6, right.Name, right.Reading));
        });
        var first = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "PersonName", box => box.IsLoaded && box.ActualWidth > 0);
        var second = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "DharmaName", box => box.ActualWidth > 0);
        var kana = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "PersonReading");
        var other = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "DharmaReading");
        Assert.IsTrue(first.TransformToVisual(second).TransformPoint(default).X < 0);
        first.Text = "山田 花子";
        kana.Text = "やまだ はなこ";
        other.Text = "しゃくみょうこう";
        second.Text = "釋";
        const string input = "架空院釋妙光";
        var elapsed = new List<double>();
        for (var i = 1; i <= input.Length; i++)
        {
            var part = input[..i];
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            second.Text = part;
            elapsed.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Assert.AreEqual(part, dharma);
        }
        Assert.AreEqual(("山田 花子", "やまだ はなこ", "しゃくみょうこう"), (name, reading, phonetic));
        TestContext.WriteLine($"WinUI synchronous text changes (ms): {string.Join(", ", elapsed)}");
    });

    [TestMethod]
    public Task ClearingTextBeforeTheNextRenderClearsTheDraft() => RunAsync(async window =>
    {
        var changes = new List<string>();
        Action<string>? select = null;
        window.Mount(ctx =>
        {
            var (value, setValue) = ctx.UseState("");
            select = setValue;
            return DankaUI.Field("Directory", "保存先", value, changes.Add);
        });
        var box = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "Directory", control => control.IsLoaded);
        box.Text = "架空台帳";
        box.Text = "";
        CollectionAssert.AreEqual(new[] { "架空台帳", "" }, changes);
        select!("別の保存先");
        await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "Directory", control => control.Text == "別の保存先");
        Assert.AreEqual(2, changes.Count);
    });

    [TestMethod]
    public Task AutoSaveWaitsForCompositionAndPreservesFocusCaretAndNewInput() => RunAsync(async window =>
    {
        var ime = DankaUI.EditingComposition;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<string>();
        var draft = "";
        var baseline = "";
        var version = 0;
        Action<int>? refresh = null;
        using var save = new AutoSaveCoordinator(() => 1, () => draft != baseline, () =>
        {
            var snapshot = draft;
            return async (_, ct) =>
            {
                requests.Add(snapshot);
                await release.Task.WaitAsync(ct);
                return () => baseline = snapshot;
            };
        }, () => refresh?.Invoke(++version), ime, default, _ => false);
        window.Mount(ctx =>
        {
            var (_, update) = ctx.UseState(0);
            refresh = update;
            return VStack(8, DankaUI.Field("AutoName", "氏名", draft, text =>
            {
                draft = text;
                save.NotifyDraftChanged();
            }), DankaUI.Field("AutoNext", "住所", "", _ => { }),
                TextBlock(save.State.ToString()).AutomationId("AutoState"));
        });
        var box = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "AutoName", control => control.IsLoaded);
        Assert.IsTrue(box.Focus(FocusState.Programmatic));
        ime.Start(box);
        try
        {
            box.Text = "やまだ";
            Assert.IsFalse(await save.FlushAsync());
            Assert.IsEmpty(requests);
            box.Text = "山田";
        }
        finally { ime.End(box); }

        var saving = save.FlushAsync();
        await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "AutoState", text => text.Text == "Saving");
        Assert.IsTrue(box.IsEnabled);
        Assert.AreNotEqual(FocusState.Unfocused, box.FocusState);
        box.Text = "山田 花子";
        box.Select(2, 0);
        release.SetResult();
        Assert.IsTrue(await saving.WaitAsync(TimeSpan.FromSeconds(6)));
        await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "AutoState", text => text.Text == "Clean");
        Assert.AreSame(box, Find(window.NativeWindow.Content, "AutoName"));
        Assert.AreNotEqual(FocusState.Unfocused, box.FocusState);
        Assert.AreEqual(2, box.SelectionStart);
        Assert.AreEqual("山田 花子", box.Text);
        CollectionAssert.AreEqual(new[] { "山田", "山田 花子" }, requests);

        var next = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "AutoNext");
        ime.Start(box);
        try
        {
            box.Text = "山田 太郎";
            Assert.IsTrue(next.Focus(FocusState.Programmatic));
            await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "AutoState",
                text => text.Text == "Clean" && baseline == "山田 太郎");
            Assert.IsFalse(ime.IsComposing);
        }
        finally { ime.End(box); }
    });

    [TestMethod]
    public Task ChangingTabsTransfersTheAccentWithoutReplacingTheButton() => RunAsync(async window =>
    {
        window.Mount(ctx =>
        {
            var (active, select) = ctx.UseState(0);
            return DankaUI.Switcher("Layers", ["背景なし", "内部用"], active, value => select(value));
        });
        var first = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Layers0");
        var next = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Layers1");
        var accent = first.Style;
        var normal = next.Style;
        Assert.AreNotSame(accent, normal);
        ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(next).GetPattern(PatternInterface.Invoke)).Invoke();
        var selected = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Layers1",
            button => AutomationProperties.GetName(button) == "内部用（選択中）");
        Assert.AreSame(next, selected);
        Assert.AreSame(accent, selected.Style);
        Assert.AreSame(normal, first.Style);
    });

    [TestMethod]
    public Task TextFieldsRequestScrollingOnlyWhenOutsideTheFormViewport() => RunAsync(async window =>
    {
        window.Mount(_ => DankaUI.FormScroll(VStack(8,
            DankaUI.Field("First", "世帯名", "架空山田家", _ => { }),
            DankaUI.Label("家族").Height(180),
            DankaUI.Field("Last", "住所", "", _ => { })).AutomationId("Fields"))
            .Width(400).Height(120).AutomationId("Form"));
        var form = await FindAsync<Microsoft.UI.Xaml.Controls.ScrollViewer>(window, "Form", view => view.ScrollableHeight > 0);
        var fields = await FindAsync<FrameworkElement>(window, "Fields");
        var first = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "First");
        var last = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "Last");
        var requests = new List<UIElement>();
        fields.BringIntoViewRequested += (_, args) => requests.Add(args.TargetElement);
        first.StartBringIntoView();
        last.StartBringIntoView();
        await FindAsync<Microsoft.UI.Xaml.Controls.ScrollViewer>(window, "Form", view => view.VerticalOffset > 0);
        Assert.IsFalse(requests.Contains(first));
        Assert.IsTrue(requests.Contains(last));
        first.StartBringIntoView();
        await FindAsync<Microsoft.UI.Xaml.Controls.ScrollViewer>(window, "Form", view => view.VerticalOffset == 0);
    });

    [TestMethod]
    public Task RelatedRecordsWrapWithinThePaneInsteadOfClippingInputs() => RunAsync(async window =>
    {
        window.Mount(_ => DankaUI.FormScroll(VStack(8,
            DankaUI.Field("FamilyName", "世帯名", "架空山田家", _ => { }),
            DankaUI.Toolbar(DankaUI.Btn("FamilyLink", "家族", () => { }).Width(220),
                DankaUI.Btn("SpaceLink", "墓所", () => { }).Width(220)))).Width(400).AutomationId("Pane"));
        var scroll = await FindAsync<Microsoft.UI.Xaml.Controls.ScrollViewer>(window, "Pane", view => view.ViewportWidth > 0);
        var first = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "FamilyLink");
        var last = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "SpaceLink");
        Assert.AreEqual(0d, scroll.ScrollableWidth);
        Assert.IsGreaterThanOrEqualTo(first.ActualHeight, last.TransformToVisual(first).TransformPoint(default).Y);
    });

    [TestMethod]
    public Task HistoricalDatePreservesTheOriginalAndRevealsEvidenceOnlyOnDemand() => RunAsync(async window =>
    {
        const string raw = "令和7年1月15日";
        var draft = DateInput.Parse(raw);
        window.Mount(_ => DankaUI.HistoricalDateInput("Death", "没年月日", draft, update => draft = update(draft)));
        var box = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "Death");
        Assert.AreEqual(raw, box.Text, "Initial date text");
        Assert.IsNull(Find(window.NativeWindow.Content, "DeathBasis"));
        var details = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "DeathDetails");
        ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(details).GetPattern(PatternInterface.Invoke)).Invoke();
        await FindAsync<Microsoft.UI.Xaml.Controls.ComboBox>(window, "DeathCalendar");
        var year = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "DeathYear");
        var month = await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "DeathMonth");
        year.Text = "2025";
        month.Text = "1";
        Assert.AreEqual("2025", draft.Year);
        Assert.AreEqual("1", draft.Month);
        Assert.AreEqual(raw, (await FindAsync<Microsoft.UI.Xaml.Controls.TextBox>(window, "Death")).Text, "Date text after editing the evidence");
    });

    [TestMethod]
    public Task VirtualGridOpensTheChosenRowByIdentity() => RunAsync(async window =>
    {
        var selected = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rows = Enumerable.Range(1, 500).ToArray();
        Action<int[]>? filter = null;
        window.Mount(ctx =>
        {
            var (visible, setVisible) = ctx.UseState(rows);
            filter = setVisible;
            return DankaUI.RecordTable("Sites", visible, n => n.ToString(), n => selected.TrySetResult(n),
                n => TextBlock(n.ToString()), ("区画", 160, n => n), ("備考", 200, n => n.ToString())).Width(280);
        });
        await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-2");
        await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "Sites-2-Expand");
        var scroll = await FindAsync<Microsoft.UI.Xaml.Controls.ScrollViewer>(window, "Sites");
        var count = await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "Sites-Count");
        Assert.AreEqual("500 件", count.Text);
        Assert.AreEqual(count.Text, AutomationProperties.GetName(count));
        scroll.UpdateLayout();
        Assert.IsGreaterThan(0d, scroll.ScrollableWidth);
        Assert.IsNull(Find(window.NativeWindow.Content, "Sites-499"));
        var vertical = VerticalScroller(scroll) ?? throw new AssertFailedException("The record list is not scrollable.");
        for (var i = 0; i < 40; i++)
            vertical.ChangeView(null, i % 2 == 0 ? vertical.ScrollableHeight : 0, null, true);
        await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-2");
        vertical.ChangeView(null, vertical.ScrollableHeight, null, true);
        await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-499");
        vertical.ChangeView(null, 0, null, true);
        await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-2");
        var sort = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-Sort-区画");
        var sortProvider = (IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(sort).GetPattern(PatternInterface.Invoke);
        sortProvider.Invoke();
        var ascending = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-Sort-区画", control => AutomationProperties.GetName(control).EndsWith('↑'));
        Assert.AreSame(sort, ascending, "Sorting replaced the active column header.");
        sortProvider.Invoke();
        await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-Sort-区画", control => AutomationProperties.GetName(control).EndsWith('↓'));
        var cell = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-499");
        var toggle = await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "Sites-499-Expand");
        Assert.IsTrue(AutomationProperties.GetName(toggle).StartsWith("499", StringComparison.Ordinal));
        ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(cell).GetPattern(PatternInterface.Invoke)).Invoke();
        Assert.AreEqual(499, await selected.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        filter!(rows[..4]);
        await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-4");
        await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "Sites-Count", label => label.Text == "4 件");
        filter(rows[4..8]);
        await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Sites-8");
        Assert.IsNull(Find(window.NativeWindow.Content, "Sites-4"));
        Assert.AreEqual("4 件", (await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "Sites-Count")).Text);
    });

    [TestMethod]
    public Task GridRestoresColumnOrderVisibilityWidthAndSortAcrossMounts() => RunAsync(async window =>
    {
        var folder = Directory.CreateTempSubdirectory("danka-native-layout-");
        try
        {
            var path = Path.Combine(folder.FullName, "preferences.json");
            var preferences = new LocalAppPreferences(path);
            Assert.IsTrue(preferences.RememberColumn("Reopened", "区画", 224));
            var rows = Enumerable.Range(1, 500).ToArray();
            TableColumnDef<int>[] columns =
            [
                new("Number", "区画", 100, n => n),
                new("Note", "備考", 96, n => n.ToString()),
                new("State", "状態", 120, n => new DankaUI.StatusCell(n.ToString()))
            ];
            Action<TableLayout>? changeLayout = null;
            void Mount(LocalAppPreferences state) => window.Mount(ctx =>
            {
                var (layout, update) = ctx.UseState(state.Table("Reopened"));
                changeLayout = update;
                return DankaUI.RecordTable("Reopened", rows, n => n.ToString(), _ => { }, null,
                    TableLayoutResolver.Resolve(columns, layout)).Width(480).Provide(DankaUI.TablePreferences, state);
            });

            Mount(preferences);
            var header = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Reopened-Sort-区画", b => b.ActualWidth > 180);
            var sort = (IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(header).GetPattern(PatternInterface.Invoke);
            sort.Invoke();
            var ascending = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Reopened-Sort-区画", b => AutomationProperties.GetName(b).EndsWith('↑'));
            ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(ascending).GetPattern(PatternInterface.Invoke)).Invoke();
            await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Reopened-Sort-区画", b => AutomationProperties.GetName(b).EndsWith('↓'));
            await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Reopened-500");
            await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Reopened-Sort-備考");
            Assert.IsTrue(preferences.RememberColumnLayout("Reopened", ["State", "Number", "Note"], ["Note"]));
            changeLayout!(preferences.Table("Reopened"));
            await FindAsync<Microsoft.UI.Xaml.Controls.ScrollViewer>(window, "Reopened",
                view => AutomationProperties.GetName(view) == "状態、区画");
            Assert.IsNull(Find(window.NativeWindow.Content, "Reopened-Sort-備考"));
            window.Mount(_ => TextBlock("別の画面").AutomationId("OtherView"));
            await FindAsync<Microsoft.UI.Xaml.Controls.TextBlock>(window, "OtherView");
            Mount(new LocalAppPreferences(path));
            await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Reopened-500");
            var restored = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Reopened-Sort-区画", b => b.ActualWidth > 0);
            var first = await FindAsync<Microsoft.UI.Xaml.Controls.Button>(window, "Reopened-Sort-状態", b => b.ActualWidth > 0);
            Assert.IsTrue(first.TransformToVisual(restored).TransformPoint(default).X < 0);
            Assert.IsNull(Find(window.NativeWindow.Content, "Reopened-Sort-備考"));
            Assert.IsNull(Find(window.NativeWindow.Content, "Reopened-1"));
            Assert.IsTrue(AutomationProperties.GetName(restored).EndsWith('↓'));
            Assert.IsGreaterThan(180d, restored.ActualWidth);
        }
        finally { folder.Delete(true); }
    });

    [TestMethod]
    public Task AnimatedMapRedrawsPublishedCamerasOnDemand() => RunAsync(async window =>
    {
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = window.NativeWindow.DispatcherQueue;
        var scale = 1;
        var ready = false;
        CanvasAnimatedControl? canvas = null;
        window.Mount(_ =>
        {
            var animation = Win2DAnimatedCanvas(static (_, _) => { }, (drawing, _, _) =>
            {
                if (!Volatile.Read(ref ready) || queue.HasThreadAccess) return;
                var camera = new MapCamera(Volatile.Read(ref scale), new(12, 16));
                var p = camera.Screen(20, 30);
                drawing.DrawRectangle(p.X, p.Y, 60, 30, Microsoft.UI.Colors.Red);
                if (p.X == 32) first.TrySetResult();
                if (p.X == 52) second.TrySetResult();
            }) with
            {
                OnCreateResources = control =>
                {
                    Assert.IsTrue(queue.HasThreadAccess);
                    Assert.AreSame(control, canvas);
                    Volatile.Write(ref ready, true);
                    control.Invalidate();
                    return Task.CompletedTask;
                }
            };
            return animation.TargetFps(60).OnMount(item =>
            {
                canvas = (CanvasAnimatedControl)item;
                canvas.Paused = true;
            });
        });
        await first.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Volatile.Write(ref scale, 2);
        canvas!.Invalidate();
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

    private static async Task<T> FindAsync<T>(ReactorWindow window, string id, Predicate<T>? matches = null, [CallerLineNumber] int line = 0) where T : FrameworkElement
    {
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while (true)
        {
            if (Find(window.NativeWindow.Content, id) is T control && (matches is null || matches(control))) return control;
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void NextFrame(object? sender, object args) => ready.TrySetResult();
            CompositionTarget.Rendering += NextFrame;
            try { await ready.Task.WaitAsync(wait.Token); }
            catch (OperationCanceledException) when (wait.IsCancellationRequested)
            {
                throw new TimeoutException($"Did not find {typeof(T).Name} with AutomationId {id} at line {line}.");
            }
            finally { CompositionTarget.Rendering -= NextFrame; }
        }
    }

    private static Microsoft.UI.Xaml.Controls.ScrollViewer? VerticalScroller(DependencyObject parent)
    {
        if (parent is Microsoft.UI.Xaml.Controls.ScrollViewer { ScrollableHeight: > 0 } scroll) return scroll;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (VerticalScroller(VisualTreeHelper.GetChild(parent, i)) is { } found) return found;
        return null;
    }

    private static DependencyObject? Find(DependencyObject parent, string id)
    {
        if (AutomationProperties.GetAutomationId(parent) == id) return parent;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (Find(VisualTreeHelper.GetChild(parent, i), id) is { } found) return found;
        return null;
    }
}
