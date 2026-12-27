using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Native = Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

internal sealed partial class AuthenticatedShell
{
    private Element LockWarning() =>
        XamlHost(static () => new Native.Button { HorizontalAlignment = HorizontalAlignment.Stretch, Visibility = Visibility.Collapsed },
            static _ => { }, "LockWarning").AutomationId("LockWarning").OnMount(element =>
            {
                var button = (Native.Button)element;
                var owner = Props.CancellationToken;
                var window = runtime.Window;
                var timer = button.DispatcherQueue.CreateTimer();
                timer.Interval = TimeSpan.FromSeconds(1);
                void Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object? args)
                {
                    if (owner.IsCancellationRequested) return;
                    if (runtime.Session.TimeUntilLock is { TotalSeconds: > 0 and <= 60 } remaining)
                    {
                        var text = $"あと {Math.Ceiling(remaining.TotalSeconds)} 秒で自動ロックします。操作を続ける";
                        button.Content = text;
                        AutomationProperties.SetName(button, text);
                        button.Visibility = Visibility.Visible;
                    }
                    else button.Visibility = Visibility.Collapsed;
                }
                void Closed(object sender, WindowEventArgs args) => Detach();
                void Detach()
                {
                    timer.Stop();
                    timer.Tick -= Tick;
                    button.Click -= ContinueSession;
                    window.Closed -= Closed;
                }
                button.Tag = (Action)Detach;
                button.Click += ContinueSession;
                window.Closed += Closed;
                timer.Tick += Tick;
                timer.Start();
                Tick(timer, null);
            }).OnUnmount(element =>
            {
                var button = (Native.Button)element;
                (button.Tag as Action)?.Invoke();
                button.Tag = null;
            });

    private void ContinueSession(object sender, RoutedEventArgs args)
    {
        runtime.Session.RecordActivity();
        ((Native.Button)sender).Visibility = Visibility.Collapsed;
    }

    private async Task ChangePasswordAsync()
    {
        var owner = Props;
        var token = owner.CancellationToken;
        if (token.IsCancellationRequested || runtime.Guard.Current?.Busy == true) return;
        var operation = Guid.NewGuid();
        Native.PasswordBox Entry(string id, string header)
        {
            var box = new Native.PasswordBox { Header = header, MaxLength = 1024 };
            AutomationProperties.SetAutomationId(box, id);
            AutomationProperties.SetName(box, header);
            box.PasswordChanged += (_, _) => operation = Guid.NewGuid();
            return box;
        }
        var current = Entry("CurrentPassword", "現在のパスワード");
        var next = Entry("NewPassword", "新しいパスワード（12文字以上）");
        var confirmation = Entry("ConfirmNewPassword", "新しいパスワードの確認");
        var error = new Native.TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(error, "PasswordError");
        var fields = new Native.StackPanel { Spacing = 12, Children = { current, next, confirmation, error } };
        var dialog = runtime.Interaction.Dialog("自分のパスワードを変更", "");
        dialog.Content = fields;
        dialog.PrimaryButtonText = "変更";
        dialog.CloseButtonText = "キャンセル";
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            if (next.Password != confirmation.Password)
            {
                error.Text = "新しいパスワードが一致しません。";
                e.Cancel = true;
                return;
            }
            var deferral = e.GetDeferral();
            current.IsEnabled = next.IsEnabled = confirmation.IsEnabled = dialog.IsPrimaryButtonEnabled = false;
            try
            {
                runtime.Session.EnsureCurrent(owner);
                var request = new ChangeOwnPassword(operation, current.Password, next.Password);
                var version = await runtime.Bus.SendAsync(request, token);
                token.ThrowIfCancellationRequested();
                var fresh = runtime.Session.Capture(Permission.Read);
                if (fresh.SessionId != owner.SessionId || fresh.User.SecurityVersion != version) throw new OperationCanceledException(token);
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    error.Text = ErrorMessage(ex);
                    e.Cancel = true;
                    current.IsEnabled = next.IsEnabled = confirmation.IsEnabled = dialog.IsPrimaryButtonEnabled = true;
                }
            }
            finally { deferral.Complete(); }
        };
        try
        {
            var done = await WorkspaceInteraction.ShowAsync(dialog, result => result == Native.ContentDialogResult.Primary, token);
            current.Password = next.Password = confirmation.Password = "";
            if (done) await runtime.Interaction.NotifyAsync("パスワードを変更しました", "次回から新しいパスワードをお使いください。", token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { current.Password = next.Password = confirmation.Password = ""; }
    }
}
