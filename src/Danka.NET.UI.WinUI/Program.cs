global using Microsoft.UI.Reactor;
global using Microsoft.UI.Reactor.Core;
global using Microsoft.UI.Reactor.Controls;
global using static Microsoft.UI.Reactor.Factories;
global using static Danka.NET.UI.WinUI.DankaUI;
global using Danka.NET.Application.Security;
global using Danka.NET.Domain.Records;
global using Zendiator;
using Danka.NET.Application;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Storage;
using Danka.NET.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Reactor.Hosting.Persistence;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Danka.NET.UI.WinUI;

internal static class Program
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref uint length, nint name);

    internal static string PreferencesPath { get; } = ResolvePreferencesPath();

    private static string ResolvePreferencesPath()
    {
        const int insufficientBuffer = 122, noPackage = 15700;
        uint length = 0;
        var directory = GetCurrentPackageFullName(ref length, 0) switch
        {
            noPackage => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            insufficientBuffer => Path.Combine(Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path, "Local"),
            var error => throw new System.ComponentModel.Win32Exception(error)
        };
        return Path.Combine(directory, "Danka.NET", "preferences.json");
    }

    private sealed class PlacementStore : IWindowPersistenceStore
    {
        private readonly LocalAppPreferences preferences = new(PreferencesPath);

        public bool TryRead(string id, out byte[] data)
        {
            data = preferences.Placement ?? [];
            return data.Length != 0;
        }

        public void Write(string id, byte[] data) => preferences.RememberPlacement(data);
    }

    [STAThread]
    public static void Main()
    {
        ReactorApp.WindowPersistenceStore = new PlacementStore();
        var area = ReactorDisplay.Primary.WorkAreaDip;
        ReactorApp.Run<WorkspaceRoot>(new WindowSpec
        {
            Title = "Danka.NET",
            Width = Math.Min(1360, area.Width), Height = Math.Min(880, area.Height),
            MinWidth = Math.Min(960, area.Width), MinHeight = Math.Min(600, area.Height),
            Backdrop = BackdropChoice.Of(BackdropKind.Mica),
            Icon = WindowIcon.FromPath(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico")),
            ExtendsContentIntoTitleBar = false
        }.WithPersistence("main", WindowStartPosition.CenterOnPrimary), host => host.Reconciler.Pool.Enabled = false);
    }
}

internal enum Area { Roster, Memorial, Tables, Burial, Protection, Admin }

internal sealed class WorkspaceRuntime : IAsyncDisposable
{
    internal static readonly Context<WorkspaceRuntime> Context = new(null!);
    private readonly ServiceProvider services = new ServiceCollection().AddDankaApplication().AddDankaLocalWorkspace()
        .AddSingleton<IMapImageCodec, MapImageCodec>()
        .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    private readonly AsyncServiceScope scope;
    private readonly CancellationTokenSource shutdown = new();
    private readonly SemaphoreSlim backupRefresh = new(0, 1);
    private Task? backup;
    public Window Window { get; }
    public IZendiator Bus { get; }
    public IAuthenticationSession Session { get; }
    public IWorkspaceLifecycle Lifecycle { get; }
    public LocalAppPreferences Preferences { get; } = new(Program.PreferencesPath);
    public WorkspaceInteraction Interaction { get; }
    public WorkspaceFileInteraction Files { get; }
    public UnsavedChangesCoordinator Guard { get; } = new();
    public AutomaticBackupResult Backup { get; private set; } = new(AutomaticBackupState.WorkspaceClosed);
    public event Action? BackupChanged;
    public event Action? SettingsChanged;
    public void RefreshSettings() => SettingsChanged?.Invoke();
    public static readonly Context<SessionLease> Lease = new(null!);
    public static readonly Context<(Area Page, bool Visible)> Location = new((Area.Roster, true));
    private enum Intent { Open, RegisterDeath, FamilyTree }
    private sealed record Destination(Area Area, Guid? Id = null, Intent Intent = Intent.Open,
        BurialCatalog? Catalog = null, int? TableYear = null);
    private Destination? destination;
    public bool HasFamilyTreeTarget => destination?.Intent == Intent.FamilyTree;
    public void OpenFamilyTree(Guid personId)
    {
        destination = new(Area.Roster, personId, Intent.FamilyTree);
        Navigated?.Invoke(Area.Roster);
    }

    public bool HasTarget => destination is not null;
    public void OpenTables(int? year)
    {
        destination = new(Area.Tables, TableYear: year);
        Navigated?.Invoke(Area.Tables);
    }
    public int? TakeTableYear()
    {
        var year = destination?.TableYear;
        destination = null;
        return year;
    }
    public Guid? TakeTarget(Area area) => TakeTarget(area, out _);
    public Guid? TakeTarget(Area area, out bool registerDeath)
    {
        var link = destination;
        destination = null;
        registerDeath = link is { Intent: Intent.RegisterDeath } && area == Area.Memorial;
        return link?.Area == area ? link.Id : null;
    }
    public (Guid? Id, BurialCatalog? Catalog) TakeBurialTarget()
    {
        var catalog = destination?.Catalog;
        return (TakeTarget(Area.Burial), catalog);
    }
    public void ClearTarget() => destination = null;
    public event Action<Area>? Navigated;
    public void Open(Area area, Guid? target = null)
    {
        destination = target is { } id ? new(area, id) : null;
        Navigated?.Invoke(area);
    }

    public void Open(BurialCatalog catalog)
    {
        destination = new(Area.Burial, Catalog: catalog);
        Navigated?.Invoke(Area.Burial);
    }

    public void OpenDeath(Guid personId)
    {
        destination = new(Area.Memorial, personId, Intent.RegisterDeath);
        Navigated?.Invoke(Area.Memorial);
    }

    public WorkspaceRuntime(Window window)
    {
        Window = window;
        scope = services.CreateAsyncScope();
        Bus = scope.ServiceProvider.GetRequiredService<IZendiator>();
        Session = services.GetRequiredService<IAuthenticationSession>();
        Lifecycle = services.GetRequiredService<IWorkspaceLifecycle>();
        IntPtr Handle() => WinRT.Interop.WindowNative.GetWindowHandle(window);
        Interaction = new(() => window.Content?.XamlRoot, Handle);
        Files = new(Handle, Interaction);
    }

    public void StartBackups() => backup ??= MonitorAsync(shutdown.Token);

    public void RefreshBackup()
    {
        if (backupRefresh.CurrentCount == 0) backupRefresh.Release();
    }

    private async Task MonitorAsync(CancellationToken token)
    {
        await using var background = services.CreateAsyncScope();
        var bus = background.ServiceProvider.GetRequiredService<IZendiator>();
        var trigger = MaintenanceTrigger.Startup;
        try
        {
            while (!token.IsCancellationRequested)
            {
                AutomaticBackupResult result;
                try { result = await Task.Run(async () => await bus.SendAsync(new RunDueBackup(trigger), token), token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch { result = new(AutomaticBackupState.Failed, ErrorCode: "AUTO_BACKUP_FAILED"); }
                if (token.IsCancellationRequested) break;
                if (Backup != result)
                {
                    Backup = result;
                    BackupChanged?.Invoke();
                }
                var closed = result.State == AutomaticBackupState.WorkspaceClosed;
                if (!closed) trigger = MaintenanceTrigger.Scheduled;
                await backupRefresh.WaitAsync(closed ? TimeSpan.FromSeconds(2) : TimeSpan.FromMinutes(1), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        shutdown.Cancel();
        if (backup is not null) await backup;
        backupRefresh.Dispose();
        shutdown.Dispose();
        await scope.DisposeAsync();
        await services.DisposeAsync();
    }
}

internal sealed class WorkspaceRoot : Component
{
    private bool closing, closed;

    public override Element Render()
    {
        var window = UseWindow()!;
        var runtime = UseMemo(() => new WorkspaceRuntime(window.NativeWindow));
        var session = UseSession(runtime);
        UseClosingGuard(() =>
        {
            if (closed) return true;
            if (!closing) _ = FinishAsync(runtime, window);
            return false;
        });
        UseEffect(() =>
        {
            var root = window.NativeWindow.Content;
            runtime.StartBackups();
            void CheckBackup(object sender, WindowActivatedEventArgs args)
            {
                if (!closing && !closed && args.WindowActivationState != WindowActivationState.Deactivated && runtime.Lifecycle.IsOpen)
                    runtime.RefreshBackup();
            }
            window.NativeWindow.Activated += CheckBackup;
            void Activity(object sender, object args) => runtime.Session.RecordActivity();
            void Shortcut(object sender, KeyRoutedEventArgs args)
            {
                runtime.Session.RecordActivity();
                if (args.Handled || runtime.Session.Current is null && args.Key != VirtualKey.Escape) return;
                var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
                    .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                if (args.Key == VirtualKey.Escape) runtime.Guard.Current?.Escape();
                else if (ctrl && args.Key == VirtualKey.S) runtime.Guard.Current?.Save();
                else if (ctrl && args.Key == VirtualKey.F) FocusSearch(root);
                else if (ctrl && args.Key == VirtualKey.K) FocusSearch(root, global: true);
                else return;
                args.Handled = true;
            }
            root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Activity), true);
            root.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Activity), true);
            root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(Shortcut), true);
            return () =>
            {
                window.NativeWindow.Activated -= CheckBackup;
                root.RemoveHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Activity));
                root.RemoveHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Activity));
                root.RemoveHandler(UIElement.KeyDownEvent, new KeyEventHandler(Shortcut));
            };
        });
        return Grid([GridSize.Star()], [GridSize.Star()],
            session is null ? Component<AuthenticationHub>() :
                Component<AuthenticatedShell, SessionLease>(session).WithKey(session.SessionId.ToString()))
            .Provide(TablePreferences, runtime.Preferences)
            .Provide(WorkspaceRuntime.Context, runtime);
    }

    private SessionLease? UseSession(WorkspaceRuntime runtime)
    {
        var (session, setSession) = UseState<SessionLease?>(null);
        UseEffect(() =>
        {
            var dispatcher = runtime.Window.DispatcherQueue;
            void Update(object? sender, EventArgs args) => dispatcher.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () =>
            {
                if (closed) return;
                runtime.ClearTarget();
                try { setSession(runtime.Session.Current is null ? null : runtime.Session.Capture(Permission.Read)); }
                catch (Application.Common.UseCaseException) { setSession(null); }
            });
            runtime.Session.Changed += Update;
            return () => runtime.Session.Changed -= Update;
        });
        return session;
    }

    private static bool FocusSearch(DependencyObject node, bool global = false)
    {
        if (node is UIElement { Visibility: Visibility.Collapsed }) return false;
        if (global && node is Microsoft.UI.Xaml.Controls.AutoSuggestBox suggest &&
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(suggest) == "GlobalSearch")
            return suggest.Focus(FocusState.Keyboard);
        if (!global && node is Microsoft.UI.Xaml.Controls.TextBox input && IsSearchField(input) && input.Focus(FocusState.Keyboard))
        {
            input.SelectAll();
            return true;
        }
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node); i++)
            if (FocusSearch(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node, i), global)) return true;
        return false;
    }

    private async Task FinishAsync(WorkspaceRuntime runtime, ReactorWindow window)
    {
        closing = true;
        try
        {
            await Task.Yield();
            if (!await runtime.Guard.CanLeaveAsync()) return;
            runtime.Window.Content.IsHitTestVisible = false;
            await runtime.DisposeAsync();
            closed = true;
            window.Close();
        }
        catch
        {
            runtime.Window.Content.IsHitTestVisible = true;
            await runtime.Interaction.ConfirmAsync("終了できませんでした", "処理を確認してから再度終了してください。", default);
        }
        finally { closing = false; }
    }
}
