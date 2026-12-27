using Danka.NET.Application.Common;
using Danka.NET.Application.Settings;
using Danka.NET.Domain.Text;
using static Danka.NET.UI.WinUI.AdminEdit;

namespace Danka.NET.UI.WinUI;

internal sealed class AdminWorkspace : WorkspaceComponent
{
    private enum Page { Audit, Users, Directory }

    private Page page;
    private bool ready;
    private IReadOnlyList<AppUserDetails> users = [];
    private DirectorySettings? directory;
    private AuditFilter applied = new();
    private bool more;
    private IReadOnlyList<AuditRow> visible = [];
    private AuditFilter filter = new();
    private string[] actors = [], entities = [], actions = [];
    private AuditRow? selected;
    private string search = "";
    private AdminEdit? baseline;
    private AdminEdit? draft;
    private AdminSubmission? pending;
    private string reason = "";
    private string password = "";

    private bool Authorized => Allowed(Permission.ReadAudit) && Allowed(Permission.ManageUsers) && Allowed(Permission.ManageSettings);
    protected override bool Dirty => draft is not null && (pending is not null || draft != baseline || password.Length > 0);
    protected override bool CanSave => Dirty && draft is { } form && Allowed(form.Access) &&
        (form.Registration is not null || !string.IsNullOrWhiteSpace(reason)) &&
        (form is not Account { User.Revision: 0 } && pending?.HasPassword != true || password.Length > 0);

    protected override Task LoadAsync(CancellationToken ct) => Authorized ? OpenAsync(Page.Audit, ct) : Task.CompletedTask;

    private async Task OpenAsync(Page next, CancellationToken ct)
    {
        if (next == Page.Directory)
        {
            directory = await Send(Permission.ManageSettings, (bus, token) => bus.SendAsync(new GetDirectorySettings(), token), ct);
        }
        else
        {
            var people = await Send(Permission.ManageUsers, (bus, token) => bus.SendAsync(new GetAppUsers(), token), ct);
            if (next == Page.Audit)
            {
                var options = await Send(Permission.ReadAudit, (bus, token) => bus.SendAsync(new GetAuditOptions(), token), ct);
                actors = Choices(people.Select(AuditFilter.Name).Append("システム").Append("復旧"));
                entities = Choices(options.Entities);
                actions = Choices(options.Actions);
                users = people;
                await ReadAuditAsync(new(), false, ct);
            }
            users = people;
        }
        if (next != Page.Audit)
        {
            visible = [];
            applied = new();
            actors = entities = actions = [];
            filter = new();
        }
        page = next;
        search = "";
        ready = true;
        Discard();
    }

    private static string[] Choices(IEnumerable<string> values) => ["", .. values.Distinct().Order()];

    protected override Element View()
    {
        if (!Authorized) return Empty("管理と監査には管理者の権限が必要です。");
        if (!ready) return string.IsNullOrEmpty(Error) ? Label("読み込み中") : Empty("管理情報を読み込めませんでした。", Btn("RetryAdmin", "再試行", () => Run(LoadAsync)));
        var main = Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
            Switcher("AdminPages", ["監査ログ", "利用者", "寺院・地区・区分"], (int)page, index =>
            {
                if (index != (int)page) Navigate(ct => OpenAsync((Page)index, ct));
            }).Margin(bottom: 12),
            (page switch
            {
                Page.Audit => AuditGrid(),
                Page.Users => UsersGrid(),
                _ => DirectoryGrid()
            }).Grid(row: 1));
        return Split(main, selected is not null || draft is not null ? Editor : null);
    }

    private Element Editor()
    {
        if (selected is { } row) return Detail($"監査ログ #{row.Event.Sequence:N0}", AuditDetails(row), Escape);
        var (title, form) = draft switch
        {
            Account account => (account.Registration ?? account.User.DisplayName, UserForm(account)),
            Temple temple => ("寺院名", Field("DirectoryTempleName", "寺院名", temple.Name, value => { if (!Busy && draft is Temple) Edit(temple with { Name = value }); })),
            Lookup lookup => (lookup.Registration ?? lookup.Name, LookupForm(lookup)),
            _ => throw new InvalidOperationException()
        };
        var needsReason = Dirty && draft.Registration is null;
        return Detail(title, form, Escape, draft.Registration is null ? "保存" : "登録", needsReason ? reason : null,
            needsReason ? value => { if (!Busy && Dirty) { reason = value; DetailChanged(); } } : null);
    }

    private Element AuditGrid()
    {
        var controls = Toolbar(
            Field("AuditFrom", "開始日（年/月/日）", filter.From, text => Filter(filter with { From = text })).Width(142),
            Field("AuditTo", "終了日（年/月/日）", filter.To, text => Filter(filter with { To = text })).Width(142),
            Field("AuditTime", "日時に含む文字", filter.Time, text => Filter(filter with { Time = text })).Width(152),
            AuditChoice("AuditActor", "操作者", actors, filter.Actor, value => Filter(filter with { Actor = value })),
            AuditChoice("AuditEntity", "対象の種類", entities, filter.Entity, value => Filter(filter with { Entity = value }), AuditText.Entity),
            AuditChoice("AuditAction", "操作", actions, filter.Action, value => Filter(filter with { Action = value }), AuditText.Action),
            Btn("ApplyAuditFilters", "絞り込む", () => Run(ct => ReadAuditAsync(filter, false, ct)), primary: true),
            Btn("ResetAuditFilters", "条件をクリア", () => Run(ct => ReadAuditAsync(new(), false, ct)), filter != new AuditFilter() || filter != applied),
            Label($"{visible.Count:N0} 件を表示", 12),
            more ? Btn("MoreAudit", "さらに読み込む", () => Run(ct => ReadAuditAsync(applied, true, ct)), filter == applied) : null);
        var grid = visible.Count == 0
            ? Empty(applied == new AuditFilter() ? "監査ログはまだありません。" : "条件に合う操作がありません。")
            : Table("AuditEventsGrid", visible, row => row.Event.Sequence.ToString(),
                row => { selected = row; Changed(); },
                ("日時", 172, row => row.LocalTime),
                ("操作者", 172, row => row.Actor),
                ("対象の種類", 160, row => AuditText.Entity(row.Event.EntityType)),
                ("操作", 160, row => AuditText.Action(row.Event.Action)),
                ("理由", 224, row => row.Event.Reason),
                ("連番", 92, row => row.Event.Sequence));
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
        Label($"操作者　{row.Actor}"),
        row.Event.ActorUserId is { } id ? Label(id.ToString(), 12) : null,
        Label($"{AuditText.Entity(row.Event.EntityType)} ・ {AuditText.Action(row.Event.Action)}", 16, true),
        Label(row.Event.EntityId.ToString(), 12),
        row.Event.Reason is { Length: > 0 } why ? Label($"理由　{why}") : null,
        AuditComparison(row),
        VStack(6, row.RecordedValues().Select((item, index) =>
            Label($"{item.Field}　{item.Value}", 13).TextWrapping().IsTextSelectionEnabled()
                .WithKey($"{index}-{item.Field}")).ToArray()),
        Label("元の記録（JSON）", 16, true),
        TextBlock(row.FormatChanges()).FontFamily("Cascadia Mono, Consolas").FontSize(12)
            .TextWrapping().IsTextSelectionEnabled().AutomationId("AuditChangesJson").AutomationName("変更内容の JSON"));

    private Element UsersGrid()
    {
        var query = SearchText.Normalize(search);
        var rows = query.Length == 0 ? users : users.Where(user =>
            SearchText.Normalize(user.DisplayName).Contains(query) || SearchText.Normalize(user.LoginName).Contains(query)).ToArray();
        return Listing(Toolbar(
            Search("AppUserSearch", search, value => SearchOn(Page.Users, value), "利用者名・表示名"),
            Btn("NewAppUser", "新しい利用者", () => Close(() =>
                Start(new Account(new(Guid.NewGuid(), 0, "", "", UserRole.Viewer, UserStatus.Active, 0)))), primary: true)),
            rows.Count == 0 ? Empty("該当する利用者がいません。") : Table("AppUsersGrid", rows, user => user.Id.ToString(),
                user =>
                {
                    if (draft is not Account account || account.User.Id != user.Id) Close(() => Start(new Account(user)));
                },
                ("表示名", 200, user => user.DisplayName),
                ("利用者名", 180, user => user.LoginName),
                ("役割", 124, user => DisplayText.Of(user.Role)),
                ("状態", 128, user => user.LockoutUntilUtc > DateTimeOffset.UtcNow ? "ロックアウト中" : Enabled(user.Status == UserStatus.Active))));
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
                Toolbar(Badge($"{until.ToLocalTime():HH:mm} までロックアウト", true),
                    Btn("UnlockAppUser", "ロック解除…", () => Run(ct => UnlockAsync(user, ct)), !Dirty)) : null,
            Field("AppUserLogin", "利用者名", user.LoginName, value => Change(current => current with { LoginName = value })),
            Field("AppUserDisplayName", "表示名", user.DisplayName, value => Change(current => current with { DisplayName = value })),
            Choice("AppUserRole", "役割", Enum.GetValues<UserRole>(), user.Role, role => DisplayText.Of(role),
                role => Change(current => current with { Role = role })),
            Check("AppUserActive", "ログインを許可", user.Status == UserStatus.Active,
                active => Change(current => current with { Status = active ? UserStatus.Active : UserStatus.Disabled })),
            Secret("AppUserPassword", user.Revision == 0 ? "初期パスワード（12文字以上）" : "新しいパスワード（変更時のみ、12文字以上）",
                password, value => { if (Active()) { password = value; DetailChanged(); } }),
            pending?.HasPassword == true ? Badge("保存結果を確認するには同じパスワードを再入力してください。", true) : null,
            self ? Label("利用者名・役割・ログイン許可・パスワードを変更すると、保存後に再ログインが必要です。", 12) : null)
            .WithKey($"account-{user.Id}");
    }

    private async Task UnlockAsync(AppUserDetails user, CancellationToken ct)
    {
        if (Dirty || !await Runtime.Interaction.ConfirmAsync("ロックアウトを解除しますか。",
            $"{user.DisplayName}（{user.LoginName}）がパスワードを再入力できるようになります。", ct)) return;
        EnsureActive(ct);
        if (draft is not Account active || active.User != user || Dirty) return;
        var command = new UnlockAppUser(Operation(user), user.Id, user.Revision, "管理者による手動解除");
        await Send(Permission.ManageUsers, (bus, token) => bus.SendAsync(command, token), ct);
        await OpenAsync(Page.Users, ct);
        Status = "ロックアウトを解除しました。";
    }

    private Element DirectoryGrid()
    {
        var settings = directory!;
        var query = SearchText.Normalize(search);
        var rows = query.Length == 0 ? settings.Lookups : settings.Lookups.Where(option =>
            SearchText.Normalize(option.LabelRaw).Contains(query) || SearchText.Normalize(option.Code).Contains(query)).ToArray();
        return Listing(VStack(12,
            Toolbar(Label(settings.TempleNameRaw, 16, true),
                Btn("EditTempleName", "寺院名を編集", () => Close(() =>
                {
                    if (directory is { } latest) Start(new Temple(latest.TempleNameRaw, latest.ContentChangeSequence));
                }), draft is not Temple)),
            Toolbar(Search("LookupSearch", search, value => SearchOn(Page.Directory, value), "名称・コード"),
                Btn("NewDistrict", "新しい地区", () => NewLookup(LookupKind.District)),
                Btn("NewHouseholdCategory", "新しい区分", () => NewLookup(LookupKind.HouseholdCategory)))),
            rows.Count == 0 ? Empty(query.Length == 0 ? "世帯の地区や区分を登録できます。" : "該当する地区・区分がありません。")
                : Table("DirectoryLookupsGrid", rows, option => option.Id.ToString(),
                    option =>
                    {
                        if (draft is not Lookup lookup || lookup.Option.Id != option.Id)
                            Close(() => Start(new Lookup(option, option.SortOrder.ToString())));
                    },
                    ("種類", 104, option => option.Kind == LookupKind.District ? "地区" : "区分"),
                    ("名称", 208, option => option.LabelRaw),
                    ("コード", 148, option => option.Code),
                    ("表示順", 96, option => option.SortOrder),
                    ("状態", 112, option => Enabled(option.IsActive))));
    }

    private void NewLookup(LookupKind kind) => Close(() =>
        Start(new Lookup(new(Guid.NewGuid(), 0, kind, "", "", 0, true), "0")));

    private Element LookupForm(Lookup lookup)
    {
        var option = lookup.Option;
        void Change(Func<Lookup, Lookup> update)
        {
            if (!Busy && draft is Lookup current && current.Option.Id == option.Id) Edit(update(current));
        }
        return VStack(12,
            Field("DirectoryLookupCode", "コード", option.Code,
                value => Change(current => current with { Option = current.Option with { Code = value } })),
            Field("DirectoryLookupLabel", "名称", option.LabelRaw,
                value => Change(current => current with { Option = current.Option with { LabelRaw = value } })),
            Field("DirectoryLookupSortOrder", "表示順", lookup.Order, value => Change(current => current with { Order = value })),
            Check("DirectoryLookupActive", "有効", option.IsActive,
                active => Change(current => current with { Option = current.Option with { IsActive = active } })),
            !option.IsActive ? Label("無効にしても既存の世帯との関連は残ります。", 12) : null)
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
        if (!Dirty) reason = "";
        DetailChanged();
    }

    protected override void Escape()
    {
        if (draft is not null || selected is not null) Close(Discard);
    }

    protected override void Discard()
    {
        selected = null;
        draft = baseline = null;
        pending = null;
        reason = password = "";
    }

    protected override void OnUnmount()
    {
        Discard();
        users = [];
        visible = [];
        applied = new();
        actors = entities = actions = [];
        filter = new();
        directory = null;
        search = "";
    }

    protected override async Task SaveAsync(CancellationToken ct)
    {
        if (draft is not { } form || !CanSave)
            throw new UseCaseException("VALIDATION_FAILED", "入力内容と保存に必要な項目を確認してください。");
        var secret = password;
        password = "";
        var input = new AdminSubmission(form, form.Registration ?? reason, secret.Length > 0);
        if (pending is not null && pending != input)
            throw new UseCaseException("SAVE_CONFIRMATION_REQUIRED", "前回と同じ入力で保存を再試行するか、入力を破棄してください。");
        pending = input;
        var operation = Operation(input);
        var committed = false;
        try
        {
            switch (form)
            {
                case Account account:
                    var userRequest = account.Request(operation, secret, input.Reason);
                    await Send(form.Access, (bus, token) => bus.SendAsync(userRequest, token), ct);
                    break;
                case Temple temple:
                    var templeRequest = new SaveTempleName(operation, temple.Sequence, temple.Name, input.Reason);
                    await Send(form.Access, (bus, token) => bus.SendAsync(templeRequest, token), ct);
                    break;
                case Lookup lookup:
                    var lookupRequest = lookup.Request(operation, input.Reason);
                    await Send(form.Access, (bus, token) => bus.SendAsync(lookupRequest, token), ct);
                    break;
            }
            committed = true;
            await OpenAsync(page, ct);
            EnsureActive(ct);
            if (form is Temple) Runtime.RefreshSettings();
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
