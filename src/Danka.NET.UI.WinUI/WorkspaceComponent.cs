using Danka.NET.Application.Ledger;
using Danka.NET.Application.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Hosting;
using Windows.System;

namespace Danka.NET.UI.WinUI;

internal abstract partial class WorkspaceComponent : Component, IWorkspaceGuard
{
    private readonly CancellationTokenSource lifetime = new();
    private SessionGuard guard = null!;
    private SessionLease owner = null!;
    private PendingOperation operation = null!;
    private Action changed = null!;
    private Action? detailChanged;
    private Func<Element>? detailContent;
    private double width;
    private double? draggedWidth;
    private double MaxPaneWidth => Math.Max(440, width / 2);
    private double PaneWidth => Math.Clamp(draggedWidth ?? Runtime.Preferences.PaneWidth, 440, MaxPaneWidth);
    protected bool CompactComparison => width <= 1200 || Runtime.Window.Content.XamlRoot?.RasterizationScale >= 1.5;
    private bool reducedMotion, visible;
    protected string? ContrastScheme { get; private set; }
    protected bool Narrow => width < 1024;
    private bool awaitingDecision;
    private (double X, double Width)? resizing;
    private bool dragged;
    private Guid inlineId;
    private string? inlineName;
    private string inlineReading = "";
    protected WorkspaceRuntime Runtime { get; private set; } = null!;
    protected Area WorkspaceArea { get; private set; }
    protected UserAccess User => owner.User;
    protected CancellationToken SessionToken => owner.CancellationToken;
    public bool Busy { get; private set; }
    protected string Status { get; set; } = "";
    protected string Error { get; set; } = "";
    protected virtual bool Dirty => false;
    protected virtual bool CanSave => false;
    protected abstract Element View();
    protected virtual Task LoadAsync(CancellationToken ct) => Task.CompletedTask;
    protected virtual Task SaveAsync(CancellationToken ct) => Task.CompletedTask;
    protected virtual void Discard() { }
    protected virtual void Escape() { }
    protected virtual void OnVisibilityChanged(bool shown) { }
    protected virtual void OnUnmount() { }

    public sealed override Element Render()
    {
        Runtime = UseContext(WorkspaceRuntime.Context);
        var (_, update) = UseReducer(0);
        changed = () => update(n => n + 1);
        width = UseWindowSize().Width;
        reducedMotion = UseReducedMotion();
        ContrastScheme = UseHighContrastScheme();
        owner = UseContext(WorkspaceRuntime.Lease);
        guard = UseProtectedQuery();
        operation = UseIdempotentMutation();
        autoSave = UseAutoSave();
        UseUnsavedGuard();
        detailContent = null;
        var view = View().Margin(16);
        var working = Busy && !awaitingDecision;
        var content = Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
            detailContent is null ? Feedback() : null, view.Grid(row: 1),
            working ? ProgressIndeterminate().Grid(rowSpan: 2).VAlign(VerticalAlignment.Top) : null);
        return SplitView(content: content).IsEnabled(!working) with { IsPaneOpen = false };
    }

    private SessionGuard UseProtectedQuery() => UseMemo(() => new SessionGuard(Runtime.Session, owner, lifetime.Token), owner);
    private PendingOperation UseIdempotentMutation()
    {
        var pending = UseRef<PendingOperation?>();
        return pending.Current ??= new();
    }

    private void UseUnsavedGuard()
    {
        (WorkspaceArea, visible) = UseContext(WorkspaceRuntime.Location);
        UseEffect(() =>
        {
            if (visible) Runtime.Guard.Current = this;
            OnVisibilityChanged(visible);
        }, visible);
        UseEffect(() =>
        {
            Run(LoadAsync);
            return () =>
            {
                if (Runtime.Guard.Current == this) Runtime.Guard.Current = null;
                lifetime.Cancel();
                autoSave.Dispose();
                operation.Clear();
                OnUnmount();
                lifetime.Dispose();
            };
        });
    }

    protected bool Allowed(Permission permission) => !owner.CancellationToken.IsCancellationRequested &&
        RolePermissions.Allows(User.Role, permission);
    protected Task<T> Send<T>(Permission permission, Func<IZendiator, CancellationToken, ValueTask<T>> request, CancellationToken ct)
    {
        var session = guard;
        var bus = Runtime.Bus;
        Task<T> Dispatch() => session.SendAsync(permission, token => request(bus, token), ct);
        return AutoSaveScope.IsActive ? Task.Run(Dispatch, ct) : Dispatch();
    }
    protected void EnsureActive(CancellationToken ct) => guard.EnsureActive(ct);
    protected Guid Operation<T>(T snapshot, Func<T, T, bool>? matches = null) where T : notnull =>
        operation.For(snapshot, matches);
    protected bool Active => visible && !lifetime.IsCancellationRequested && !owner.CancellationToken.IsCancellationRequested;
    protected void Changed() { if (Active) changed(); }
    protected void DetailChanged() { if (Active) (detailChanged ?? changed)(); }
    protected void Run(Func<CancellationToken, Task> action) => _ = RunAsync(action);

    protected async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (!Active || Busy) return;
        if (AutoSaving && (!await FlushAutoSaveAsync() || !Active || Busy)) return;
        Busy = true;
        Error = Status = "";
        Changed();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, owner.CancellationToken);
        try
        {
            EnsureActive(linked.Token);
            await action(linked.Token);
        }
        catch (Exception ex) { if (Active) Error = ErrorMessage(ex); }
        finally { Busy = false; Changed(); }
    }

    protected void Navigate(Func<CancellationToken, Task> action) => _ = NavigateAsync(action);

    private async Task NavigateAsync(Func<CancellationToken, Task> action)
    {
        if (!Active || Runtime.Guard.Current != this || !await Runtime.Guard.CanLeaveAsync()) return;
        if (!Active || Runtime.Guard.Current != this || Busy || Dirty || HasNewPersonChanges || AutoSaving) return;
        ResetAutoSave();
        await RunAsync(action);
    }

    protected void Close(Action action) => Navigate(_ => { action(); return Task.CompletedTask; });

    bool IWorkspaceGuard.HasUnsavedInput => Dirty || HasNewPersonChanges || AutoSaving;

    async Task<bool> IWorkspaceGuard.CanLeaveAsync()
    {
        if (!Active || Busy || AutoSaving) return false;
        if (!Dirty && !HasNewPersonChanges) return true;
        var accepted = false;
        await RunAsync(async ct => accepted = await ConfirmAsync(ct));
        return accepted && Active;
    }

    protected async ValueTask<T> AwaitDecisionAsync<T>(ValueTask<T> decision)
    {
        awaitingDecision = true;
        Changed();
        try { return await decision; }
        finally { awaitingDecision = false; Changed(); }
    }

    protected Element ColumnSettings<T>(string id, string table, TableColumnDef<T>[] definitions) =>
        Btn(id + "ColumnsButton", "列の設定…", () => Run(async ct =>
        {
            var preferences = Runtime.Preferences;
            var result = await AwaitDecisionAsync(Runtime.Interaction.ChooseColumnsAsync(id, definitions, preferences.Table(table), ct));
            EnsureActive(ct);
            if (result is { } layout && !preferences.RememberColumnLayout(table, layout.Order, layout.Hidden))
                Error = "列の設定を保存できませんでした。";
        }));

    private async Task<bool> ConfirmAsync(CancellationToken ct)
    {
        if (!Dirty && !HasNewPersonChanges) return true;
        var autoSaveBlocked = AutoSaveActive && !HasNewPersonChanges;
        var canSave = !autoSaveBlocked && CanSave && !HasNewPersonChanges;
        var decision = await AwaitDecisionAsync(Runtime.Interaction.ConfirmUnsavedAsync(canSave, ct, autoSaveBlocked));
        EnsureActive(ct);
        if (decision == UnsavedDecision.Discard) { Reset(); return true; }
        if (!canSave || decision != UnsavedDecision.Save) return false;
        await SaveAsync(ct);
        EnsureActive(ct);
        if (Dirty || Error.Length != 0) return false;
        operation.Clear();
        return true;
    }

    private void Reset()
    {
        ResetAutoSave();
        Discard();
        CancelNewPerson();
        operation.Clear();
        Status = Error = "";
        Changed();
    }

    void IWorkspaceGuard.Save() => Save();
    void IWorkspaceGuard.Escape() { if (Active && !Busy) Escape(); }
    protected void Save()
    {
        if (Busy || !Active || EditingComposition.IsComposing) return;
        if (AutoSaveActive)
        {
            _ = FlushAutoSaveAsync();
            return;
        }
        if (CanSave && !HasNewPersonChanges) Run(async ct =>
        {
            await SaveAsync(ct);
            EnsureActive(ct);
            if (!Dirty && Error.Length == 0) operation.Clear();
        });
    }

    private Element? Feedback() => Error.Length != 0
        ? Label(Error).AutomationId("WorkspaceError").Foreground(Theme.SystemCritical).Margin(12, 8)
        : Status.Length != 0 ? Badge(Status).AutomationId("WorkspaceStatus").Margin(12, 8) : null;

    private sealed class DetailPane(WorkspaceComponent workspace) : Component
    {
        public override Element Render()
        {
            var (_, update) = UseReducer(0);
            UseEffect(() =>
            {
                void Refresh() => update(n => n + 1);
                workspace.detailChanged = Refresh;
                return () => { if (workspace.detailChanged == Refresh) workspace.detailChanged = null; };
            });
            if (workspace.SessionToken.IsCancellationRequested || workspace.detailContent is not { } build) return Border(null);
            return build().Provide(WorkspaceRuntime.Lease, workspace.owner)
                .Provide(WorkspaceRuntime.Context, workspace.Runtime)
                .Provide(WorkspaceRuntime.Location, (workspace.WorkspaceArea, workspace.visible))
                .Provide(TablePreferences, workspace.Runtime.Preferences);
        }
    }

    private ReactorHostControl CreateDetailHost()
    {
        var host = new ReactorHostControl
        {
            ComponentFactory = () => new DetailPane(this),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        host.Reconciler.Pool.Enabled = true;
        return host;
    }

    protected Element Split(Element main, Func<Element>? detail)
    {
        detailContent = detail;
        var pane = detail is null ? null : XamlHost(CreateDetailHost, _ => detailChanged?.Invoke(), nameof(DetailPane))
            .OnUnmount(element => ((ReactorHostControl)element).Dispose());
        return SplitView(pane, main).PaneBackground(Theme.SolidBackground)
            .Set(view => view.PanePlacement = Microsoft.UI.Xaml.Controls.SplitViewPanePlacement.Right)
            .OnMount(element => ((Microsoft.UI.Xaml.Controls.SplitView)element).PaneClosing += KeepPaneOpen)
            .OnUnmount(element => ((Microsoft.UI.Xaml.Controls.SplitView)element).PaneClosing -= KeepPaneOpen) with
        {
            IsPaneOpen = detail is not null,
            DisplayMode = Narrow ? Microsoft.UI.Xaml.Controls.SplitViewDisplayMode.Overlay : Microsoft.UI.Xaml.Controls.SplitViewDisplayMode.Inline,
            OpenPaneLength = Math.Min(PaneWidth, Math.Max(240, width - 88))
        };
    }

    private void KeepPaneOpen(Microsoft.UI.Xaml.Controls.SplitView sender, Microsoft.UI.Xaml.Controls.SplitViewPaneClosingEventArgs args) =>
        args.Cancel = detailContent is not null && Active;

    protected Element Detail(string title, Element body, Action close, string saveLabel = "保存",
        Element? header = null, Element? footer = null)
    {
        var content = Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            VStack(8, header, Label(title, 20, true).TextTrimming(TextTrimming.CharacterEllipsis)
                .Set(label => label.MaxLines = 2).ToolTip(title)).Margin(16),
            Btn("ClosePane", "閉じる", close).SubtleButton().ToolTip("Esc").Grid(column: 1).Margin(8),
            FormScroll(body).Grid(row: 1, columnSpan: 2).Padding(16, 4),
            VStack(8, Feedback(), footer,
                AutoSaveActive ? AutoSaveBar() : Dirty ? Toolbar(Badge("未保存", true),
                    Btn("Save", saveLabel, Save, Dirty && CanSave && !HasNewPersonChanges, true).ToolTip("Ctrl+S"),
                    Btn("CancelEdit", "元に戻す", Reset)).WithKey("ManualSave") : null)
                .Padding(16, 12).Grid(row: 2, columnSpan: 2));
        var pane = Grid([GridSize.Px(8), GridSize.Star()], [GridSize.Star()], Grip(), content.Grid(column: 1))
            .OnKeyDown((_, args) =>
            {
                if (args.Handled || args.Key != VirtualKey.Escape || Busy) return;
                args.Handled = true;
                Escape();
            });
        if (!reducedMotion) pane = pane.Transition(Transition.Enter(Transition.Fade), Curve.Ease(160, Easing.EaseOut));
        return pane;
    }

    private Element Grip() => Button(Border(null).Width(1).Background(Theme.DividerStroke), () =>
        {
            if (dragged) { dragged = false; return; }
            SetPaneWidth(PaneWidth >= 500 ? 440 : MaxPaneWidth);
        }).SubtleButton().Padding(0).Width(8).VAlign(VerticalAlignment.Stretch)
        .AutomationId("DetailSplitter").AutomationName("詳細の幅を調整").ToolTip("ドラッグまたは左右キーで幅を調整")
        .OnMount(element =>
        {
            element.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(StartResize), true);
            element.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Resize), true);
            element.PointerCaptureLost += EndResize;
        })
        .OnUnmount(element =>
        {
            element.RemoveHandler(UIElement.PointerPressedEvent, new PointerEventHandler(StartResize));
            element.RemoveHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Resize));
            element.PointerCaptureLost -= EndResize;
            resizing = null;
            draggedWidth = null;
        })
        .OnKeyDown((_, e) =>
        {
            if (e.Key is not (VirtualKey.Left or VirtualKey.Right)) return;
            e.Handled = true;
            SetPaneWidth(PaneWidth + (e.Key == VirtualKey.Left ? 8 : -8));
        });

    private void StartResize(object sender, PointerRoutedEventArgs e)
    {
        dragged = false;
        resizing = (e.GetCurrentPoint(null).Position.X, PaneWidth);
    }

    private void Resize(object sender, PointerRoutedEventArgs e)
    {
        if (resizing is not { } start || !e.Pointer.IsInContact) return;
        var delta = start.X - e.GetCurrentPoint(null).Position.X;
        if (Math.Abs(delta) < 2 && !dragged) return;
        dragged = true;
        draggedWidth = Math.Clamp(start.Width + delta, 440, MaxPaneWidth);
        Changed();
    }

    private void EndResize(object sender, PointerRoutedEventArgs e)
    {
        resizing = null;
        if (draggedWidth is { } value) SetPaneWidth(value);
    }

    private void SetPaneWidth(double value)
    {
        draggedWidth = null;
        if (!Runtime.Preferences.RememberPane(Math.Clamp(value, 440, MaxPaneWidth)) && Error.Length == 0)
            Error = "詳細の幅を保存できませんでした。";
        Changed();
    }

    protected bool HasNewPersonChanges => inlineName is not null || inlineReading.Length != 0;
    protected void CancelNewPerson() { inlineName = null; inlineReading = ""; inlineId = default; }

    protected Element NewPerson(string initialName, Action<LookupHit> saved, Action cancel) =>
        VStack(8, NameField("InlineName", "氏名", inlineName ?? initialName, s => { inlineName = s; DetailChanged(); },
                suggest => { inlineReading = suggest(inlineReading) ?? ""; DetailChanged(); }),
            Field("InlineReading", "読み", inlineReading, s => { inlineReading = s; DetailChanged(); }),
            Toolbar(Btn("InlineRegister", "名簿に登録して追加", () => Run(async ct =>
            {
                if (inlineId == Guid.Empty) inlineId = Guid.NewGuid();
                var input = new PersonInput(inlineName ?? initialName, inlineReading);
                var command = new SavePerson(Operation((inlineId, input)), inlineId, 0, input);
                var result = await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(command, token), ct);
                CancelNewPerson();
                saved(new(result.Id, input.NameRaw, input.ReadingRaw ?? ""));
            }), Allowed(Permission.EditLedger), true),
            Btn("InlineCancel", "戻る", () => { CancelNewPerson(); cancel(); Changed(); })));
}
