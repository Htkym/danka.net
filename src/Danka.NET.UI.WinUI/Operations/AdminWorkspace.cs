using Danka.NET.Application.Common;
using Danka.NET.Application.Settings;
using Danka.NET.Application.Storage;
using Microsoft.UI.Xaml;
using Danka.NET.Domain.Text;
using static Danka.NET.UI.WinUI.AdminEdit;

namespace Danka.NET.UI.WinUI;

internal sealed class AdminWorkspace : WorkspaceComponent
{
    private enum Page { Basic, Directory, Users, Audit }

    private Page page;
    private bool ready;
    private IReadOnlyList<AppUserDetails> users = [];
    private DirectorySettings? directory;
    private AuditFilter applied = new();
    private bool more;
    private IReadOnlyList<AuditRow> visible = [];
    private AuditFilter filter = new();
    private string[] actors = [], entities = [];
    private AuditRow? selected;
    private string search = "";
    private AdminEdit? baseline;
    private AdminEdit? draft;
    private AdminSubmission? pending;
    private bool customIdle;
    private LookupKind lookupKind;
    private string password = "";

    private bool Authorized => Allowed(Permission.ReadAudit) && Allowed(Permission.ManageUsers) && Allowed(Permission.ManageSettings);
    protected override bool Dirty => draft is not null && (pending is not null || draft != baseline || password.Length > 0);
    protected override bool CanSave => Dirty && draft is { } form && Allowed(form.Access) &&
        (form is not Account { User.Revision: 0 } && pending?.HasPassword != true || password.Length > 0);

    protected override object? AutoSaveTarget => draft switch
    {
        Temple => Page.Basic,
        Lookup { Option.Revision: > 0 } lookup => lookup.Option.Id,
        _ => null
    };

    protected override Func<Guid, CancellationToken, Task<Action>>? CaptureAutoSave()
    {
        if (draft is Temple temple && baseline is Temple original)
        {
            var request = temple.Request(Guid.Empty, original);
            return async (operation, ct) =>
            {
                var saved = await Send(Permission.ManageSettings, (bus, token) =>
                    bus.SendAsync(request with { OperationId = operation }, token), ct);
                return () =>
                {
                    directory = saved;
                    baseline = temple with { Sequence = saved.ContentChangeSequence };
                    draft = ((Temple)draft!) with { Sequence = saved.ContentChangeSequence };
                    if (saved.TempleNameRaw != original.Name) Runtime.RefreshSettings();
                };
            };
        }
        if (draft is Lookup lookup)
        {
            var request = lookup.Request(Guid.Empty);
            return async (operation, ct) =>
            {
                var saved = await Send(Permission.ManageSettings, (bus, token) =>
                    bus.SendAsync(request with { OperationId = operation }, token), ct);
                return () =>
                {
                    baseline = new Lookup(saved);
                    draft = new Lookup(((Lookup)draft!).Option with { Revision = saved.Revision });
                    directory = directory! with { Lookups = directory.Lookups.Select(row => row.Id == saved.Id ? saved : row).ToArray() };
                };
            };
        }
        return null;
    }

    protected override Task LoadAsync(CancellationToken ct) => Authorized
        ? OpenAsync(Runtime.TakeTarget(Area.Admin) == Guid.Empty ? Page.Directory : Page.Basic, ct) : Task.CompletedTask;

    private async Task OpenAsync(Page next, CancellationToken ct)
    {
        Temple? basic = null;
        if (next is Page.Directory or Page.Basic)
        {
            var settings = await Send(Permission.ManageSettings, (bus, token) => bus.SendAsync(new GetDirectorySettings(), token), ct);
            if (next == Page.Basic)
            {
                var backup = await Send(Permission.ManageSettings, (bus, token) => bus.SendAsync(new GetProtectionOverview(), token), ct);
                if (backup.CurrentContentSequence != settings.ContentChangeSequence)
                    throw new UseCaseException("CONFLICT", "設定が変更されました。もう一度開いてください。");
                basic = new Temple(settings.TempleNameRaw, settings.ContentChangeSequence, backup.Configuration.AutoLockMinutes.ToString());
            }
            directory = settings;
        }
        else
        {
            var people = await Send(Permission.ManageUsers, (bus, token) => bus.SendAsync(new GetAppUsers(), token), ct);
            if (next == Page.Audit)
            {
                var options = await Send(Permission.ReadAudit, (bus, token) => bus.SendAsync(new GetAuditOptions(), token), ct);
                actors = Choices(people.Select(AuditFilter.Name).Append("システム").Append("復旧"));
                entities = Choices(options.Entities);
                users = people;
                await ReadAuditAsync(new(), false, ct);
            }
            users = people;
        }
        if (next != Page.Audit)
        {
            visible = [];
            applied = new();
            actors = entities = [];
            filter = new();
        }
        page = next;
        search = "";
        ready = true;
        Discard();
        baseline = draft = basic;
    }

    private static string[] Choices(IEnumerable<string> values) => ["", .. values.Distinct().Order()];

    protected override Element View()
    {
        if (!Authorized) return Empty("設定の変更には管理者の権限が必要です。");
        if (!ready) return string.IsNullOrEmpty(Error) ? Label("読み込み中") : Empty("設定を読み込めませんでした。", Btn("RetryAdmin", "再試行", () => Run(LoadAsync)));
        var main = Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
            Switcher("AdminPages", ["基本設定", "地区と区分", "利用者", "操作履歴"], (int)page, index =>
            {
                if (index != (int)page) Navigate(ct => OpenAsync((Page)index, ct));
            }).Margin(bottom: 12),
            (page switch
            {
                Page.Basic => BasicSettings((Temple)draft!),
                Page.Audit => AuditGrid(),
                Page.Users => UsersGrid(),
                _ => DirectoryGrid()
            }).Grid(row: 1));
        return Split(main, selected is not null || draft is Account or Lookup ? Editor : null);
    }

    private Element Editor()
    {
        if (selected is { } row) return Detail("操作履歴", AuditDetails(row), Escape);
        var (title, form) = draft switch
        {
            Account account => (account.Registration ?? account.User.DisplayName, UserForm(account)),
            Lookup lookup => (lookup.Registration ?? lookup.Name, LookupForm(lookup)),
            _ => throw new InvalidOperationException()
        };
        return Detail(title, form, Escape, draft.Registration is null ? "保存" : "登録");
    }

    private Element BasicSettings(Temple input)
    {
        var preferences = Runtime.Preferences;
        var path = preferences.LastWorkspaceDirectory;
        void Change(Func<Temple, Temple> update)
        {
            if (!Busy && draft is Temple current) Edit(update(current));
        }
        Element Card(string title, params Element?[] items) =>
            Border(VStack(12, [Label(title, 18, true), .. items]).Padding(20)).Background(Theme.LayerFill).CornerRadius(8);

        var shared = Card("この台帳の設定",
            Field("DirectoryTempleName", "寺院名", input.Name, name => Change(current => current with { Name = name })),
            PresetField("AutoLockPreset", "離席時の自動ロック", "AutoLockMinutes", "時間（1〜1,440分）",
                SettingPreset.LockTimes, input.Idle, customIdle, value => customIdle = value,
                text => Change(current => current with { Idle = text })),
            AutoSaveActive ? AutoSaveBar() : Toolbar(
                Btn("Save", "保存", Save, CanSave, true).ToolTip("Ctrl+S"),
                Btn("CancelEdit", "元に戻す", () => { Discard(); Changed(); }, Dirty)));
        var local = Card("このパソコンの設定",
            SettingToggle("AutoSaveEnabled", "編集内容を自動で保存する（おすすめ）", preferences.AutoSaveEnabled,
                value => Close(() =>
                {
                    if (!preferences.TrySetAutoSaveEnabled(value)) Error = "自動保存の設定を保存できませんでした。";
                    else Runtime.RefreshSettings();
                })),
            SettingToggle("SkipSignIn", "次回からパスワード入力を省略する", preferences.SkipSignIn,
                value => Navigate(ct => SetSkipSignInAsync(value, ct))),
            Label("一人で使うパソコン専用です。ほかの人も管理者として開けるようになります。", 12),
            path is null ? null : Toolbar(Label(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), 14, true).ToolTip(path),
                Btn("OpenWorkspaceFolder", "フォルダーを開く", () => Run(ct => OpenFolderAsync(path, ct)))));
        return FormScroll(Narrow ? VStack(12, shared, local) : Pair(shared, local));
    }

    private async Task SetSkipSignInAsync(bool value, CancellationToken ct)
    {
        if (value && !await Runtime.Interaction.ConfirmAsync("パスワード入力を省略しますか。",
            "このパソコンを使える人は誰でも管理者として台帳を開けます。共用のパソコンでは有効にしないでください。", ct)) return;
        EnsureActive(ct);
        if (Authorized && !Runtime.Preferences.TrySetSkipSignIn(value)) Error = "ログインの設定を保存できませんでした。";
    }

    private static Task OpenFolderAsync(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UseCaseException("WORKSPACE_PATH_INVALID", "台帳の保存先フォルダーを開けません。");
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true, Verb = "open" });
        return Task.CompletedTask;
    }

    private Element AuditGrid()
    {
        var controls = Toolbar(
            CalendarDatePicker(filter.From, date => Filter(filter with { From = date })).PlaceholderText("開始日")
                .AutomationId("AuditFrom").AutomationName("開始日").Width(144),
            CalendarDatePicker(filter.To, date => Filter(filter with { To = date })).PlaceholderText("終了日")
                .AutomationId("AuditTo").AutomationName("終了日").Width(144),
            AuditChoice("AuditActor", "操作した人", actors, filter.Actor, value => Filter(filter with { Actor = value })),
            AuditChoice("AuditEntity", "対象", entities, filter.Entity, value => Filter(filter with { Entity = value }), AuditText.Entity),
            Btn("ApplyAuditFilters", "絞り込む", () => Run(ct => ReadAuditAsync(filter, false, ct)), primary: true),
            Btn("ResetAuditFilters", "条件をクリア", () => Run(ct => ReadAuditAsync(new(), false, ct)), filter != new AuditFilter() || filter != applied),
            Label($"{visible.Count:N0} 件を表示", 12),
            more ? Btn("MoreAudit", "さらに読み込む", () => Run(ct => ReadAuditAsync(applied, true, ct)), filter == applied) : null);
        var grid = visible.Count == 0
            ? Empty(applied == new AuditFilter() ? "操作履歴はまだありません。" : "条件に合う操作がありません。")
            : Table("AuditEventsGrid", visible, row => row.Event.Sequence.ToString(),
                row => { selected = row; Changed(); },
                ("日時", 172, row => row.LocalTime),
                ("操作した人", 172, row => row.Actor),
                ("対象", 160, row => AuditText.Entity(row.Event.EntityType)),
                ("操作", 224, row => AuditText.Action(row.Event.Action)));
        return Listing(controls, grid);
    }

    private static Element AuditChoice(string id, string header, string[] values, string selectedValue, Action<string> update,
        Func<string, string>? label = null) =>
        Choice(id, header, values, selectedValue, value => value.Length == 0 ? "すべて" : label?.Invoke(value) ?? value, update).Width(160);

    private void Filter(AuditFilter next)
    {
        if (page != Page.Audit || filter == next) return;
        filter = next;
        Changed();
    }

    private async Task ReadAuditAsync(AuditFilter conditions, bool append, CancellationToken ct)
    {
        var request = new GetAuditEvents(append && visible.Count > 0 ? visible[^1].Event.Sequence : null, 100, conditions.Conditions(users));
        var events = await Send(Permission.ReadAudit, (bus, token) => bus.SendAsync(request, token), ct);
        var names = users.ToDictionary(user => user.Id);
        var rows = events.Select(entry => AuditRow.From(entry, names));
        visible = (append ? visible.Concat(rows) : rows).ToArray();
        filter = applied = conditions;
        more = events.Count == request.Limit;
        if (!append) selected = null;
    }

    private static Element? AuditComparison(AuditRow row)
    {
        var differences = row.Differences();
        if (differences.Count == 0) return null;
        Element Line(string field, string before, string after, bool heading = false) =>
            Grid([GridSize.Star(), GridSize.Star(), GridSize.Star()], [GridSize.Auto],
                Label(field, 13, heading), Label(before, 13, heading).Margin(left: 6).Grid(column: 1),
                Label(after, 13, heading).Margin(left: 6).Grid(column: 2));
        return VStack(8, Line("項目", "変更前", "変更後", true),
            VStack(8, differences.Select((diff, index) => Line(diff.Field, diff.Before, diff.After).WithKey($"{index}-{diff.Field}")).ToArray())).AutomationId("AuditComparison");
    }

    private static Element AuditDetails(AuditRow row) => VStack(12,
        Label(row.LocalTime),
        Label($"操作した人　{row.Actor}"),
        Label($"{AuditText.Entity(row.Event.EntityType)} ・ {AuditText.Action(row.Event.Action)}", 16, true),
        AuditComparison(row),
        VStack(6, row.RecordedValues().Select((item, index) =>
            Label($"{item.Field}　{item.Value}", 13).TextWrapping().IsTextSelectionEnabled()
                .WithKey($"{index}-{item.Field}")).ToArray()),
        Expander("技術詳細を見る", VStack(8,
            row.Event.ActorUserId is { } id ? Label($"利用者ID　{id}", 12).IsTextSelectionEnabled() : null,
            Label($"対象ID　{row.Event.EntityId}", 12).IsTextSelectionEnabled(),
            Label("元の記録（JSON）", 16, true),
            TextBlock(row.FormatChanges()).FontFamily("Cascadia Mono, Consolas").FontSize(12)
                .TextWrapping().IsTextSelectionEnabled().AutomationId("AuditChangesJson").AutomationName("変更内容の JSON")))
            .AutomationId("AuditTechnical").WithKey(row.Event.Sequence.ToString()));

    private Element UsersGrid()
    {
        var query = SearchText.Normalize(search);
        var rows = query.Length == 0 ? users : users.Where(user =>
            SearchText.Normalize(user.DisplayName).Contains(query) || SearchText.Normalize(user.LoginName).Contains(query)).ToArray();
        return Listing(Toolbar(
            Search("AppUserSearch", search, value => SearchOn(Page.Users, value), "ログインID・表示名"),
            Btn("NewAppUser", "新しい利用者", () => Close(() =>
                Start(new Account(new(Guid.NewGuid(), 0, "", "", UserRole.Viewer, UserStatus.Active, 0)))), primary: true)),
            rows.Count == 0 ? Empty("該当する利用者がいません。") : Table("AppUsersGrid", rows, user => user.Id.ToString(),
                user =>
                {
                    if (draft is not Account account || account.User.Id != user.Id) Close(() => Start(new Account(user)));
                },
                ("表示名", 200, user => user.DisplayName),
                ("ログインID", 180, user => user.LoginName),
                ("役割", 124, user => DisplayText.Of(user.Role)),
                ("状態", 128, user => user.LockoutUntilUtc > DateTimeOffset.UtcNow ? "ログイン制限中" : Enabled(user.Status == UserStatus.Active))));
    }

    private Element UserForm(Account account)
    {
        var user = account.User;
        var self = user.Id == User.UserId;
        bool Active() => !Busy && draft is Account editing && editing.User.Id == user.Id;
        void Change(Func<AppUserDetails, AppUserDetails> update)
        {
            if (Active() && draft is Account current) Edit(new Account(update(current.User)));
        }
        return VStack(12,
            user.LockoutUntilUtc is { } until && until > DateTimeOffset.UtcNow ?
                Toolbar(Badge($"{until.ToLocalTime():HH:mm} までログイン制限中", true),
                    Btn("UnlockAppUser", "制限を解除する", () => Run(ct => UnlockAsync(user, ct)), !Dirty)) : null,
            Field("AppUserLogin", "ログインID（半角英数）", user.LoginName, value => Change(current => current with { LoginName = value }), japanese: false),
            Field("AppUserDisplayName", "画面に表示する名前（例: 住職）", user.DisplayName, value => Change(current => current with { DisplayName = value })),
            Choice("AppUserRole", "役割", Enum.GetValues<UserRole>(), user.Role, role => role switch
            {
                UserRole.Administrator => "管理者（すべての設定・バックアップ可）",
                UserRole.Editor => "入力担当（名簿・過去帳・年忌・図面の編集と出力）",
                _ => "閲覧のみ（見るだけ・印刷不可）"
            },
                role => Change(current => current with { Role = role })),
            Check("AppUserActive", "ログインを許可", user.Status == UserStatus.Active,
                active => Change(current => current with { Status = active ? UserStatus.Active : UserStatus.Disabled })),
            Secret("AppUserPassword", user.Revision == 0 ? "初期パスワード（12文字以上）" : "新しいパスワード（変更時のみ、12文字以上）",
                password, value => { if (Active()) { password = value; DetailChanged(); } }),
            pending?.HasPassword == true ? Badge("保存結果を確認するには同じパスワードを再入力してください。", true) : null,
            self ? Label("ログインID・役割・ログイン許可・パスワードを変更すると、保存後に再ログインが必要です。", 12) : null)
            .WithKey($"account-{user.Id}");
    }

    private async Task UnlockAsync(AppUserDetails user, CancellationToken ct)
    {
        if (Dirty || !await Runtime.Interaction.ConfirmAsync("ログイン制限を解除しますか。",
            $"{user.DisplayName}（{user.LoginName}）がパスワードを再入力できるようになります。", ct)) return;
        EnsureActive(ct);
        if (draft is not Account active || active.User != user || Dirty) return;
        var command = new UnlockAppUser(Operation(user), user.Id, user.Revision);
        await Send(Permission.ManageUsers, (bus, token) => bus.SendAsync(command, token), ct);
        await OpenAsync(Page.Users, ct);
        Status = "ログイン制限を解除しました。";
    }

    private Element DirectoryGrid()
    {
        var query = SearchText.Normalize(search);
        var district = lookupKind == LookupKind.District;
        var rows = directory!.Lookups.Where(row => row.Kind == lookupKind &&
            (query.Length == 0 || SearchText.Normalize(row.LabelRaw).Contains(query))).ToArray();
        var controls = Toolbar(
            Switcher("LookupKind", ["地区", "区分"], (int)lookupKind, index => Close(() =>
            {
                Discard();
                search = "";
                lookupKind = (LookupKind)index;
            })),
            Search("LookupSearch", search, value => SearchOn(Page.Directory, value), "名前"),
            Btn(district ? "NewDistrict" : "NewHouseholdCategory", district ? "新しい地区" : "新しい区分",
                () => NewLookup(lookupKind), primary: true));
        return Listing(controls, rows.Length == 0
            ? Empty(query.Length == 0 ? "名前を入力して登録できます。" : "該当する名前がありません。")
            : FormScroll(VStack(6, rows.Select((row, index) =>
                Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                    Button(HStack(8, Label(row.LabelRaw, 15, true), !row.IsActive ? Badge("非表示") : null),
                        () => Close(() => Start(new Lookup(directory!.Lookups.Single(item => item.Id == row.Id)))))
                        .AutomationId($"EditLookup-{row.Id}").AutomationName(row.LabelRaw)
                        .HAlign(HorizontalAlignment.Stretch).HorizontalContentAlignment(HorizontalAlignment.Left),
                    HStack(4,
                        Btn($"MoveLookupUp-{row.Id}", "↑ 上へ", () => MoveLookup(row, rows[index - 1], true),
                            query.Length == 0 && index > 0),
                        Btn($"MoveLookupDown-{row.Id}", "↓ 下へ", () => MoveLookup(row, rows[index + 1], false),
                            query.Length == 0 && index + 1 < rows.Length)).Grid(column: 1)).WithKey(row.Id.ToString()))
                .ToArray())).AutomationId("DirectoryLookupsGrid"));
    }

    private void MoveLookup(LookupOption row, LookupOption neighbor, bool up) => Navigate(async ct =>
    {
        var rows = directory!.Lookups;
        var source = rows.Single(item => item.Id == row.Id);
        var other = rows.Single(item => item.Id == neighbor.Id);
        var request = new MoveHouseholdLookup(Operation((source, other, up)), source.Id, source.Revision, other.Id, other.Revision, up);
        var saved = await Send(Permission.ManageSettings, (bus, token) => bus.SendAsync(request, token), ct);
        Discard();
        directory = saved;
    });

    private void NewLookup(LookupKind kind) => Close(() =>
    {
        var last = directory!.Lookups.Where(row => row.Kind == kind).Select(row => row.SortOrder).DefaultIfEmpty().Max();
        Start(new Lookup(new(Guid.NewGuid(), 0, kind, "", "", last == int.MaxValue ? last : last + 1, true)));
    });

    private Element LookupForm(Lookup lookup)
    {
        var option = lookup.Option;
        void Change(Func<LookupOption, LookupOption> update)
        {
            if (!Busy && draft is Lookup current && current.Option.Id == option.Id) Edit(new Lookup(update(current.Option)));
        }
        return VStack(12,
            Field("DirectoryLookupLabel", "名前", option.LabelRaw, value => Change(current => current with { LabelRaw = value }),
                placeholder: lookup.Name == "地区" ? "例: 東地区" : "例: 檀家"),
            SettingToggle("DirectoryLookupInactive", "使わない（一覧の選択肢から隠す）", !option.IsActive,
                inactive => Change(current => current with { IsActive = !inactive })))
            .WithKey($"lookup-{option.Id}");
    }

    private static Element Listing(Element toolbar, Element table) =>
        Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()], toolbar.Margin(bottom: 12), table.Grid(row: 1));

    private static StatusCell Enabled(bool active) => new(active ? "有効" : "無効", !active);

    private void SearchOn(Page target, string text)
    {
        if (page != target) return;
        search = text;
        Changed();
    }

    private void Start(AdminEdit form)
    {
        Discard();
        baseline = draft = form;
    }

    private void Edit(AdminEdit value)
    {
        draft = value;
        NotifyDraftChanged();
        DetailChanged();
    }

    protected override void Escape()
    {
        if (draft is Account or Lookup || selected is not null) Close(Discard);
    }

    protected override void Discard()
    {
        selected = null;
        if (page == Page.Basic && baseline is Temple) draft = baseline;
        else draft = baseline = null;
        pending = null;
        customIdle = false;
        password = "";
    }

    protected override void OnUnmount()
    {
        Discard();
        users = [];
        visible = [];
        applied = new();
        actors = entities = [];
        filter = new();
        directory = null;
        baseline = draft = null;
        search = "";
    }

    protected override async Task SaveAsync(CancellationToken ct)
    {
        if (draft is not { } form || !CanSave)
            throw new UseCaseException("VALIDATION_FAILED", "入力内容と保存に必要な項目を確認してください。");
        if (form is Account account && pending is null)
        {
            if (!await Runtime.Interaction.ConfirmAsync(account.Registration is null ? "利用者の設定を変更しますか。" : "利用者を登録しますか。",
                $"{account.User.DisplayName}（{account.User.LoginName}）　{DisplayText.Of(account.User.Role)}　{DisplayText.Of(account.User.Status)}", ct))
                return;
            EnsureActive(ct);
            if (draft != form || !CanSave) return;
        }
        var secret = password;
        password = "";
        var input = new AdminSubmission(form, secret.Length > 0);
        if (pending is not null && pending != input)
            throw new UseCaseException("SAVE_CONFIRMATION_REQUIRED", "前回と同じ入力で保存を再試行するか、入力を破棄してください。");
        pending = input;
        var operation = Operation(input);
        var committed = false;
        try
        {
            if (form is Account user)
            {
                var command = user.Request(operation, secret);
                await Send(form.Access, (bus, token) => bus.SendAsync(command, token), ct);
            }
            else
            {
                var save = CaptureAutoSave() ?? throw new UseCaseException("VALIDATION_FAILED", "入力内容を確認してください。");
                var apply = await save(operation, ct);
                EnsureActive(ct);
                if (draft != form) return;
                apply();
            }
            committed = true;
            await OpenAsync(page, ct);
            EnsureActive(ct);
            Status = "保存しました。";
        }
        catch (UseCaseException error) when (!committed && error.Code is "PASSWORD_POLICY" or "LOGIN_CONFLICT" or
            "LAST_ADMINISTRATOR" or "VALIDATION_FAILED" or "LOGIN_INVALID" or "CONFLICT")
        {
            pending = null;
            throw;
        }
    }
}
