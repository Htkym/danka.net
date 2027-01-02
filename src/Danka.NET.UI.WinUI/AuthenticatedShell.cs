using Danka.NET.Application.Burial;
using Danka.NET.Application.Settings;
using Danka.NET.Application.Storage;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

internal sealed partial class AuthenticatedShell : Component<SessionLease>
{
    private WorkspaceRuntime runtime = null!;
    private string temple = "";
    private Area area;
    private bool switching;
    private int settingsRead;
    private Action refresh = null!;
    private int version;
    private long? contentSequence;
    private readonly Dictionary<Area, int> mounted = new() { [Area.Roster] = 0 };

    public override Element Render()
    {
        runtime = UseContext(WorkspaceRuntime.Context);
        var ((area, mounted), update) = UseReducer(NavigationSnapshot());
        refresh = UseCallback(() => update(_ => NavigationSnapshot()));
        var (width, _) = UseWindowSize();
        bool wide = width >= 1280;
        UseEffect(() =>
        {
            runtime.Navigated += Navigate;
            runtime.SettingsChanged += FetchSettings;
            runtime.BackupChanged += refresh;
            FetchSettings();
            return () =>
            {
                runtime.Navigated -= Navigate;
                runtime.SettingsChanged -= FetchSettings;
                runtime.BackupChanged -= refresh;
            };
        });
        var admin = Props.User.Role == UserRole.Administrator;
        var navigation = Grid([GridSize.Star()], [GridSize.Star(), GridSize.Auto],
            VStack(4, Destination(Area.Roster, "名簿・家系図", "名簿", "\uE716"),
                Destination(Area.Memorial, "過去帳・年忌", "過去帳", "\uE8A5"),
                RolePermissions.Allows(Props.User.Role, Permission.ExportLedgerPdf)
                    ? Destination(Area.Tables, "表作成", "表作成", "\uE80A") : null,
                Destination(Area.Burial, "墓所・区画図", "墓所", "\uE707")),
            admin ? VStack(4, Destination(Area.Protection, "バックアップ", "バックアップ", "\uE72E"),
                Destination(Area.Admin, "設定", "設定", "\uE713")).Grid(row: 1) : null).Padding(8, 16);
        Element Workspace(Area page) => page switch
        {
            Area.Memorial or Area.Tables => Component<MemorialWorkspace>(),
            Area.Burial => Component<BurialWorkspace>(),
            Area.Protection when admin => Component<ProtectionWorkspace>(),
            Area.Admin when admin => Component<AdminWorkspace>(),
            _ => Component<RosterWorkspace>()
        };
        var path = runtime.Preferences.LastWorkspaceDirectory ?? "";
        var status = runtime.Backup;
        var (label, warning) = status.State switch
        {
            AutomaticBackupState.NotConfigured => ("自動バックアップ未設定", true),
            _ when status.ErrorCode == AutomaticBackupResult.DestinationUnavailable => ("バックアップ先に接続できません", true),
            AutomaticBackupState.Failed => ("バックアップ失敗", true),
            AutomaticBackupState.Running => ("バックアップ中", false),
            _ when status.ErrorCode is not null => ("バックアップ要確認", true),
            AutomaticBackupState.Succeeded => ("バックアップ済み", false),
            AutomaticBackupState.WorkspaceClosed => ("バックアップ確認中", false),
            _ => ("自動バックアップ有効", false)
        };
        var user = DropDownButton(Props.User.DisplayName, ContentFlyout(VStack(8,
                Label(DisplayText.Of(Props.User.Role), 16, true),
                Btn("ChangeOwnPassword", "自分のパスワードを変更", () => _ = ChangePasswordAsync()).SubtleButton(),
                Guide()))).AutomationId("Account").AutomationName("利用者メニュー");
        var backup = Badge(label, warning);
        var backupStatus = admin && warning
            ? (Element)Button(backup, () => _ = SwitchAsync(Area.Protection)).SubtleButton().AutomationName($"{label}　バックアップを開く")
            : backup;
        var header = Grid([GridSize.Auto, GridSize.Star(), GridSize.Auto], [GridSize.Auto],
            HStack(12, runtime.Lifecycle.IsDemo ? Badge("試用台帳").ToolTip(path) : null,
                width >= 1200 ? Badge(runtime.Preferences.AutoSaveEnabled ? "自動保存オン" : "自動保存オフ")
                    .AutomationId("AutoSaveBadge").ToolTip(path) : null).VAlign(VerticalAlignment.Center),
            EntityLookupPicker("GlobalSearch", "台帳を横断検索", LookupKindTarget.All,
                hit => _ = SwitchAsync(hit.Target, hit.Id)).Provide(WorkspaceRuntime.Lease, Props)
                .MaxWidth(480).Margin(16, 0).Grid(column: 1),
            HStack(8, backupStatus.AutomationId("BackupStatus").ToolTip(status.LastSuccessfulAtUtc is { } at
                    ? $"最終成功　{at.ToLocalTime():yyyy/MM/dd HH:mm}" : "バックアップ成功の記録がありません"),
                user.MaxWidth(172), Btn("Lock", "ロック", () => _ = LockAsync()).SubtleButton()).Grid(column: 2))
            .Padding(16, 6);
        return Grid([GridSize.Px(wide ? 220 : 108), GridSize.Star()], [GridSize.Auto, GridSize.Auto, GridSize.Star()],
            header.Grid(columnSpan: 2), LockWarning().Grid(row: 1, columnSpan: 2), navigation.Grid(row: 2),
            Border(Grid([GridSize.Star()], [GridSize.Star()], mounted.Select(item =>
                Border(Workspace(item.Key).Provide(WorkspaceRuntime.Location, (item.Key, item.Key == area)))
                    .IsVisible(item.Key == area).WithKey($"{item.Key}-{item.Value}")).ToArray())
                .Provide(WorkspaceRuntime.Lease, Props)).Background(Theme.LayerFill).CornerRadius(8)
                .Grid(row: 2, column: 1));

        Element Destination(Area target, string name, string shortName, string glyph)
        {
            var icon = Icon(FontIcon(glyph, fontSize: 16)).VAlign(VerticalAlignment.Center);
            var destination = wide ? HStack(12, icon, Label(name, 14, area == target)) :
                VStack(4, icon.Center(), Label(shortName, 12, area == target).Center());
            var button = Button(destination, () => _ = SwitchAsync(target))
                .SubtleButton()
                .Padding(12, 12)
                .HAlign(HorizontalAlignment.Stretch).HorizontalContentAlignment(wide ? HorizontalAlignment.Left : HorizontalAlignment.Center)
                .AutomationId("Nav" + target).AutomationName(name).ToolTip(name);
            return area == target ? button.Background(Theme.SubtleFill).Foreground(Theme.AccentText)
                .AutomationName(name + "（選択中）").BorderThickness(4, 0, 0, 0).BorderBrush(Theme.AccentText) : button;
        }
    }

    private (Area, KeyValuePair<Area, int>[]) NavigationSnapshot() => (area, mounted.ToArray());

    private void Navigate(Area target)
    {
        if (runtime.HasTarget) mounted.Remove(target);
        if (area is Area.Admin or Area.Protection) mounted.Remove(area);
        if (!mounted.ContainsKey(target)) mounted[target] = ++version;
        area = target;
        refresh();
    }

    private async Task SwitchAsync(Area target, Guid? record = null)
    {
        if (switching || area == target && record is null) return;
        switching = true;
        try
        {
            var origin = area;
            var session = Props;
            var owner = runtime.Guard.Current;
            if (!await runtime.Guard.CanLeaveAsync() || session.CancellationToken.IsCancellationRequested) return;
            var guard = new SessionGuard(runtime.Session, session, session.CancellationToken);
            var catalog = target == Area.Burial && record is null && !mounted.ContainsKey(target)
                ? await guard.SendAsync(Permission.Read, token => runtime.Bus.SendAsync(new GetBurialCatalog(), token), default)
                : null;
            var sequence = catalog?.ContentChangeSequence ?? (await guard.SendAsync(Permission.Read,
                token => runtime.Bus.SendAsync(new GetDirectorySettings(), token), default)).ContentChangeSequence;
            if (origin != area || owner != runtime.Guard.Current || owner is { Busy: true } or { HasUnsavedInput: true }) return;
            if (contentSequence != sequence)
            {
                foreach (var stale in mounted.Keys.Where(page => page != area).ToArray()) mounted.Remove(stale);
                contentSequence = sequence;
            }
            if (catalog is null) runtime.Open(target, record);
            else runtime.Open(catalog);
        }
        catch (OperationCanceledException) when (Props.CancellationToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!Props.CancellationToken.IsCancellationRequested)
                await runtime.Interaction.NotifyAsync("画面を切り替えられません", ErrorMessage(error), Props.CancellationToken);
        }
        finally { switching = false; }
    }

    private async Task LockAsync()
    {
        var token = Props.CancellationToken;
        try
        {
            if (await runtime.Guard.CanLockAsync(() => runtime.Interaction.ConfirmAsync("処理中にロックしますか。",
                "未保存の入力を破棄します。保存処理の結果は、再ログイン後に確認してください。", token).AsTask())
                && !token.IsCancellationRequested) runtime.Session.Lock();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void FetchSettings() => _ = ReadAsync();
    private async Task ReadAsync()
    {
        var generation = ++settingsRead;
        var session = Props;
        try
        {
            var guard = new SessionGuard(runtime.Session, session, session.CancellationToken);
            var result = await guard.SendAsync(Permission.Read, token => runtime.Bus.SendAsync(new GetDirectorySettings(), token), default);
            if (generation != settingsRead || session.CancellationToken.IsCancellationRequested) return;
            temple = result.TempleNameRaw;
            contentSequence ??= result.ContentChangeSequence;
        }
        catch (Exception)
        {
            if (generation != settingsRead || session.CancellationToken.IsCancellationRequested) return;
            temple = "寺院名を取得できません";
        }
        runtime.Window.Title = temple.Length == 0 ? "Danka.NET" : $"Danka.NET　{temple}";
        refresh();
    }
}
