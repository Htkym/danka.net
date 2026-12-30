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
    private int preferenceFailures;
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
                Destination(Area.Burial, "墓所・区画図", "墓所", "\uE707")),
            admin ? VStack(4, Destination(Area.Protection, "保全・持出し", "保全", "\uE72E"),
                Destination(Area.Admin, "管理・監査", "管理", "\uE713")).Grid(row: 1) : null).Padding(8, 16);
        Element Workspace(Area page) => page switch
        {
            Area.Memorial => Component<MemorialWorkspace>(),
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
                Guide(),
                admin ? Check("SkipSignIn", "ログインを省略する", runtime.Preferences.SkipSignIn, ToggleSkip) : null,
                admin ? Label("共用PCでは使用禁止。次回から管理者として自動ログインします。", 12).MaxWidth(256) : null)))
                .AutomationId("Account").AutomationName("利用者とログイン設定").WithKey($"Account-{preferenceFailures}");
        var backup = Badge(label, warning);
        var backupStatus = admin && warning
            ? (Element)Button(backup, () => _ = SwitchAsync(Area.Protection)).SubtleButton().AutomationName($"{label}　保全を開く")
            : backup;
        var title = TitleBar(temple.Length == 0 ? "Danka.NET" : $"Danka.NET　{temple}").AutoRefreshDragRegions()
            .Content(HStack(8, width >= 1200 ? Badge(runtime.Lifecycle.IsDemo ? "試用台帳" : "保存先").ToolTip(path).AutomationName(path) : null,
                width >= 1530 ? TextBlock(path).MaxWidth(172).TextTrimming(TextTrimming.CharacterEllipsis)
                    .ToolTip(path).VAlign(VerticalAlignment.Center) : null,
                EntityLookupPicker("GlobalSearch", "台帳を横断検索", LookupKindTarget.All,
                    hit => _ = SwitchAsync(hit.Target, hit.Id)).Provide(WorkspaceRuntime.Lease, Props)
                    .Width(Math.Clamp(width - 838, 160, 384)),
                backupStatus.AutomationId("BackupStatus").ToolTip(status.LastSuccessfulAtUtc is { } at
                    ? $"最終成功　{at.ToLocalTime():yyyy/MM/dd HH:mm}" : "バックアップ成功の記録がありません")))
            .RightHeader(HStack(8, user, Btn("Lock", "ロック", () => _ = LockAsync()).SubtleButton()));
        return Grid([GridSize.Px(wide ? 220 : 88), GridSize.Star()], [GridSize.Auto, GridSize.Auto, GridSize.Star()],
            title.Grid(columnSpan: 2), LockWarning().Grid(row: 1, columnSpan: 2), navigation.Grid(row: 2),
            Border(Grid([GridSize.Star()], [GridSize.Star()], mounted.Select(item =>
                Border(Workspace(item.Key).Provide(WorkspaceRuntime.Visible, item.Key == area))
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

    private void ToggleSkip(bool value)
    {
        if (Props.CancellationToken.IsCancellationRequested || Props.User.Role != UserRole.Administrator) return;
        if (!runtime.Preferences.TrySetSkipSignIn(value))
        {
            preferenceFailures++;
            _ = ReportPreferenceFailureAsync();
        }
        refresh();
    }

    private async Task ReportPreferenceFailureAsync()
    {
        var state = runtime.Preferences.SkipSignIn ? "有効" : "無効";
        try
        {
            await runtime.Interaction.NotifyAsync("ログインの設定を保存できません",
                $"ログインの省略は{state}なままです。アプリの設定ファイルに書き込めるか確認してください。", Props.CancellationToken);
        }
        catch (OperationCanceledException) when (Props.CancellationToken.IsCancellationRequested) { }
    }

    private void FetchSettings() => _ = ReadAsync();
    private async Task ReadAsync()
    {
        try
        {
            var guard = new SessionGuard(runtime.Session, Props, Props.CancellationToken);
            var result = await guard.SendAsync(Permission.Read, token => runtime.Bus.SendAsync(new GetDirectorySettings(), token), default);
            temple = result.TempleNameRaw;
            contentSequence ??= result.ContentChangeSequence;
        }
        catch (Exception) { temple = "寺院名を取得できません"; }
        if (!Props.CancellationToken.IsCancellationRequested) refresh();
    }
}
