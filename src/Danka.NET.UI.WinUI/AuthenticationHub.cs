using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Microsoft.UI.Xaml;
using Windows.System;

namespace Danka.NET.UI.WinUI;

internal sealed class AuthenticationHub : Component, IWorkspaceGuard
{
    private enum Mode { Recent, Open, Create, Restore, Upgrade, Login, Recovery }
    private WorkspaceRuntime runtime = null!;
    private Action refresh = null!;
    private Mode mode;
    private string directory = "", temple = "", login = "", name = "", password = "", confirmation = "";
    private string archive = "", recovery = "", existingLogin = "", existingPassword = "", error = "";
    private string? pendingCode;
    private bool demo, replace;
    public bool Busy { get; private set; }

    public override Element Render()
    {
        runtime = UseContext(WorkspaceRuntime.Context);
        var ((mode, directory, _), update) = UseReducer((Mode.Recent, "", Revision: 0));
        refresh = () => update(previous => (this.mode, this.directory, previous.Revision + 1));
        UseEffect(() =>
        {
            runtime.Window.Title = "Danka.NET";
            runtime.Guard.Current = this;
            runtime.Preferences.RefreshSkipSignIn();
            this.directory = runtime.Preferences.LastWorkspaceDirectory ?? "";
            this.mode = runtime.Lifecycle.IsOpen ? Mode.Login : this.directory.Length > 0 ? Mode.Recent : Mode.Open;
            refresh();
            return () =>
            {
                if (runtime.Guard.Current == this) runtime.Guard.Current = null;
                ClearSecrets();
            };
        });
        var title = mode switch
        {
            Mode.Recent => "前回の台帳を開く", Mode.Create => "新しい台帳", Mode.Restore => "バックアップから復旧",
            Mode.Upgrade => "台帳を最新バージョンへ更新する", Mode.Login => "ログイン", Mode.Recovery => "回復コードの保管", _ => "台帳を開く"
        };
        Element path = mode is Mode.Recent or Mode.Login or Mode.Upgrade or Mode.Recovery
            ? Label(directory).Foreground(Theme.SecondaryText)
            : Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                Field("WorkspaceDirectory", mode == Mode.Restore ? "復旧先フォルダー" : "保存先フォルダー", directory, s => this.directory = s, japanese: false),
                Btn("ChooseDirectory", "フォルダーを選ぶ…", () => Run(async () =>
                    this.directory = await runtime.Interaction.ChooseDirectoryAsync(default) ?? this.directory))
                    .Grid(column: 1).Margin(8, 0, 0, 0).VAlign(VerticalAlignment.Bottom));
        var submit = mode switch
        {
            Mode.Create => "台帳を作成", Mode.Restore => "復旧する…", Mode.Login => "ログイン",
            Mode.Recovery => "回復コードを記録する", Mode.Upgrade => "台帳を更新する…", _ => "台帳を開く"
        };
        var fields = VStack(16, Label(title, 20, true),
            mode == Mode.Create ? Label("台帳の保存先と寺院名", 16, true) : null,
            mode == Mode.Upgrade ? Label("元のデータはそのまま安全に残した状態で、新しい形式へコピーして更新します。") : null,
            path,
            mode == Mode.Create ? Field("TempleName", "寺院名", temple, s => temple = s) : null,
            mode == Mode.Create ? Check("Demo", "試用データとして作成する", demo, v => { demo = v; refresh(); }) : null,
            mode == Mode.Restore ? RestoreFields() : null,
            mode == Mode.Create ? Label("管理者の登録", 16, true) : null,
            mode is Mode.Create or Mode.Restore or Mode.Upgrade or Mode.Login ?
                Field("LoginName", mode == Mode.Login ? "ログインID" : "管理者のログインID", login, s => login = s, japanese: false) : null,
            mode == Mode.Create ? Field("AdministratorName", "画面に表示する名前", name, s => name = s, placeholder: "例: 住職・事務担当") : null,
            mode is Mode.Create or Mode.Restore or Mode.Upgrade or Mode.Login ?
                Secret("Password", mode is Mode.Create or Mode.Restore ? "管理者パスワード（12文字以上）" : "パスワード",
                    password, s => password = s).OnKeyDown((_, e) =>
                    {
                        if (e.Key == VirtualKey.Enter && mode == Mode.Login) { e.Handled = true; Save(); }
                    }) : null,
            mode is Mode.Create or Mode.Restore ? Label("ほかで使っていない長いパスワードにしましょう。複数の言葉と数字の組み合わせがおすすめです。", 12) : null,
            mode is Mode.Create or Mode.Restore ? Secret("PasswordConfirmation", "パスワードの確認", confirmation, s => confirmation = s) : null,
            error.Length == 0 ? null : Label(error).Foreground(Theme.SystemCritical).AutomationId("HubError"),
            Busy ? ProgressIndeterminate() : null,
            Btn("HubPrimary", submit, Save, !Busy, true).HAlign(HorizontalAlignment.Stretch),
            runtime.Preferences.SkipSignIn ? VStack(8,
                Label("ログイン省略が有効です。誰でも管理者として開けます。共用PCや実データでは使用しないでください。", 12),
                Btn("DisableSkipSignIn", "ログイン省略をオフにする", () =>
                {
                    error = runtime.Preferences.TrySetSkipSignIn(false) ? "" : "設定を保存できません。ログインの省略は有効なままです。";
                    refresh();
                })) : null,
            mode == Mode.Login && runtime.Preferences.SkipSignIn ?
                Btn("Resume", "ログインを省略して再開", () => Run(AutoLoginAsync)) : null,
            mode is Mode.Open or Mode.Recent ? Toolbar(
                mode == Mode.Recent ? Link("Other", "別の保存先", Mode.Open) : null,
                mode == Mode.Open && runtime.Preferences.LastWorkspaceDirectory is not null ? Link("Recent", "前回の保存先", Mode.Recent) : null,
                Link("Create", "新規作成", Mode.Create), Link("Restore", "バックアップから復旧", Mode.Restore)) :
            mode is Mode.Create or Mode.Restore or Mode.Upgrade ? Link("Back", "戻る", Mode.Open) : null)
            .WithKey(mode.ToString()).Padding(32);
        return Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
            Guide().HAlign(HorizontalAlignment.Right).Margin(16, 4),
            FormScroll(Border(fields).Background(Theme.LayerFill).CornerRadius(8).MaxWidth(508).Margin(24)
                .HAlign(HorizontalAlignment.Stretch).VAlign(VerticalAlignment.Center)).Grid(row: 1)
                .IsEnabled(!Busy).Set(scroll => scroll.VerticalContentAlignment = VerticalAlignment.Center));
    }

    private Element RestoreFields() => VStack(12,
        Field("Archive", "バックアップまたは移行用ファイル", archive, s => archive = s, japanese: false),
        Btn("ChooseArchive", "ファイルを選択…", () => Run(async () => archive = await runtime.Interaction.ChooseArchiveAsync(default) ?? archive)),
        Secret("RecoveryCode", "回復コード", recovery, s => recovery = s),
        Check("ReplaceExisting", "既存の保存先を置き換える", replace, b => { replace = b; refresh(); }),
        replace ? Field("ExistingLogin", "現在の管理者のログインID", existingLogin, s => existingLogin = s, japanese: false) : null,
        replace ? Secret("ExistingPassword", "現在の管理者パスワード", existingPassword, s => existingPassword = s) : null);

    private Element Link(string id, string label, Mode next) =>
        HyperlinkButton(label, onClick: () => Switch(next)).AutomationId("Hub" + id).AutomationName(label);

    private void Switch(Mode next)
    {
        if (Busy || pendingCode is not null) return;
        Run(async () =>
        {
            if (!await ConfirmAbandonAsync()) return;
            ClearSecrets();
            temple = name = archive = existingLogin = "";
            login = next == Mode.Create ? "admin" : "";
            demo = replace = false;
            directory = next == Mode.Recent ? runtime.Preferences.LastWorkspaceDirectory ?? "" : "";
            mode = next;
        });
    }

    public void Escape()
    {
        if (mode is Mode.Create or Mode.Restore or Mode.Upgrade) Switch(Mode.Open);
    }

    public async Task<bool> CanLeaveAsync()
    {
        if (Busy) return false;
        if (pendingCode is not null)
        {
            await ExecuteAsync(AcknowledgeAsync);
            return pendingCode is null;
        }
        return await ConfirmAbandonAsync();
    }

    private async Task<bool> ConfirmAbandonAsync()
    {
        var edited = mode is Mode.Create or Mode.Restore or Mode.Upgrade &&
            (demo || replace || new[] { directory, temple, name, archive, password, confirmation, recovery, mode == Mode.Create && login == "admin" ? "" : login, existingLogin, existingPassword }
                .Any(value => value.Length > 0));
        return !edited || await runtime.Interaction.ConfirmUnsavedAsync(false, default) == UnsavedDecision.Discard;
    }

    public void Save() => Run(SubmitAsync);
    private void Run(Func<Task> action) => _ = ExecuteAsync(action);

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (Busy) return;
        Busy = true;
        error = "";
        refresh();
        try { await action(); }
        catch (Exception ex) { error = ErrorMessage(ex); }
        finally { Busy = false; if (runtime.Guard.Current == this) refresh(); }
    }

    private async Task SubmitAsync()
    {
        if (mode == Mode.Login)
        {
            try { await runtime.Bus.SendAsync(new SignIn(login, password)); }
            finally { ClearSecrets(); }
            return;
        }
        var skipWasVisible = runtime.Preferences.SkipSignIn;
        if (mode == Mode.Recovery)
        {
            await AcknowledgeAsync();
            if (mode == Mode.Login && skipWasVisible) await AutoLoginAsync();
            return;
        }
        if (string.IsNullOrWhiteSpace(directory)) throw new UseCaseException("VALIDATION_FAILED", "保存先フォルダーを選択してください。");
        directory = Path.GetFullPath(directory);
        try
        {
            if ((mode is Mode.Create or Mode.Restore) && password != confirmation)
                throw new UseCaseException("VALIDATION_FAILED", "確認用パスワードが一致しません。");
            switch (mode)
            {
                case Mode.Create:
                    var result = await runtime.Bus.SendAsync(new CreateWorkspace(directory, new(temple, demo, login, name, password)));
                    pendingCode = result.RecoveryCode;
                    break;
                case Mode.Restore:
                    if (!await runtime.Interaction.ConfirmAsync("台帳を復旧しますか。", $"{archive} から {directory} に復旧します。" +
                        (replace ? "既存の保存先を置き換えます。" : "空の復旧先を使用します。"), default)) return;
                    var setup = new WorkspaceRestoreSetup(archive, recovery, login, password, replace,
                        replace ? existingLogin : null, replace ? existingPassword : null);
                    var restored = await runtime.Bus.SendAsync(new RestoreWorkspace(directory, setup, ConfirmRestoredAsync));
                    if (!restored.RecoveryCodeAcknowledged) pendingCode = restored.RecoveryCode;
                    break;
                case Mode.Upgrade:
                    if (!await runtime.Interaction.ConfirmAsync("台帳を最新バージョンへ更新しますか。", "元のデータはそのまま安全に残した状態で、新しい形式へコピーして更新します。", default)) return;
                    await runtime.Bus.SendAsync(new UpgradeWorkspace(directory, login, password));
                    break;
                default:
                    try { await runtime.Bus.SendAsync(new OpenWorkspace(directory)); }
                    catch (UseCaseException ex) when (ex.Code == "WORKSPACE_UPGRADE_REQUIRED") { mode = Mode.Upgrade; return; }
                    break;
            }
        }
        finally { ClearSecrets(); }
        mode = pendingCode is null ? Mode.Login : Mode.Recovery;
        if (!runtime.Preferences.RememberWorkspace(directory))
            error = "前回の保存先を記録できません。次回はこのフォルダーを選び直してください。";
        await AcknowledgeAsync();
        if (mode == Mode.Login && skipWasVisible) await AutoLoginAsync();
    }

    private async Task AutoLoginAsync()
    {
        if (pendingCode is null && runtime.Preferences.RefreshSkipSignIn())
            await runtime.Bus.SendAsync(new SignInAutomatically());
    }

    private async Task AcknowledgeAsync()
    {
        if (pendingCode is not null && await runtime.Interaction.ShowRecoveryCodeAsync(pendingCode, default))
        {
            pendingCode = null;
            mode = Mode.Login;
        }
    }

    private async ValueTask<bool> ConfirmRestoredAsync(string code, CancellationToken ct)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!runtime.Window.DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                completion.TrySetResult(await runtime.Interaction.ConfirmRestoredRecoveryCodeAsync(code, ct));
            }
            catch (Exception ex) { completion.TrySetException(ex); }
        })) return false;
        return await completion.Task.ConfigureAwait(false);
    }

    private void ClearSecrets() => password = confirmation = existingPassword = recovery = "";
}
