using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Danka.NET.UI.WinUI;

public sealed partial class WorkspaceInteraction(Func<XamlRoot?> getRoot, Func<IntPtr> getWindowHandle)
{
    private static readonly SemaphoreSlim DialogGate = new(1, 1);
    private readonly Func<XamlRoot?> _getRoot = getRoot ?? throw new ArgumentNullException(nameof(getRoot));
    private readonly Func<IntPtr> _getWindowHandle = getWindowHandle ?? throw new ArgumentNullException(nameof(getWindowHandle));

    public async ValueTask<string?> ChooseDirectoryAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _getWindowHandle());
        var folder = await picker.PickSingleFolderAsync().AsTask(cancellationToken);
        return folder?.Path;
    }

    public async ValueTask<string?> ChooseArchiveAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".dankabackup"); picker.FileTypeFilter.Add(".dankaexport");
        InitializeWithWindow.Initialize(picker, _getWindowHandle());
        var file = await picker.PickSingleFileAsync().AsTask(cancellationToken);
        return file?.Path;
    }

    public async ValueTask<UnsavedDecision> ConfirmUnsavedAsync(bool canSave, CancellationToken cancellationToken, bool autoSaveBlocked = false)
    {
        var dialog = autoSaveBlocked
            ? Dialog("保存できていない変更があります", "このまま移動すると、保存していない変更は失われます。")
            : Dialog("入力内容を保存しますか。", "現在の入力内容を保存または破棄してください。キャンセルすると編集を続けられます。");
        if (!autoSaveBlocked) dialog.PrimaryButtonText = "保存";
        dialog.IsPrimaryButtonEnabled = canSave;
        dialog.SecondaryButtonText = autoSaveBlocked ? "変更を破棄する" : "破棄";
        dialog.CloseButtonText = autoSaveBlocked ? "戻って修正する" : "キャンセル";
        dialog.DefaultButton = canSave ? ContentDialogButton.Primary : ContentDialogButton.Close;
        var root = dialog.XamlRoot;
        var previous = FocusManager.GetFocusedElement(root) as Control;
        var decision = await ShowAsync(dialog, result => result switch
        {
            ContentDialogResult.Primary => UnsavedDecision.Save,
            ContentDialogResult.Secondary => UnsavedDecision.Discard,
            _ => UnsavedDecision.Cancel
        }, cancellationToken);
        if (decision == UnsavedDecision.Cancel && !cancellationToken.IsCancellationRequested &&
            previous is { IsLoaded: true, IsEnabled: true } && previous.XamlRoot == root)
            previous.Focus(FocusState.Programmatic);
        return decision;
    }

    public async ValueTask NotifyAsync(string title, string message, CancellationToken cancellationToken)
    {
        var dialog = Dialog(title, message);
        dialog.CloseButtonText = "閉じる";
        await ShowAsync(dialog, static result => result, cancellationToken);
    }

    public async ValueTask<bool> ConfirmAsync(string title, string message, CancellationToken cancellationToken)
    {
        var dialog = Dialog(title, message);
        dialog.PrimaryButtonText = "続ける";
        dialog.CloseButtonText = "キャンセル";
        return await ShowAsync(dialog, result => result == ContentDialogResult.Primary, cancellationToken);
    }

    public ValueTask<bool> ShowRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken) =>
        ShowRecoveryCodeAsync(recoveryCode, "回復コードを保管してください。", "安全な場所に記録してから閉じてください。記録した後は再表示できません。",
            "あとで記録する", "安全な場所に記録してから「記録しました」を選んでください。あとで記録する場合は、この画面をもう一度開けます。", cancellationToken);

    public ValueTask<bool> ConfirmRestoredRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken) =>
        ShowRecoveryCodeAsync(recoveryCode, "新しい回復コードを保管してください。", "安全な場所に記録してから復旧を完了してください。",
            "復旧を中止する", "安全な場所に記録してから「記録しました」を選んでください。中止すると復旧は完了せず、保存先は切り替わりません。", cancellationToken);

    private async ValueTask<bool> ShowRecoveryCodeAsync(string recoveryCode, string title, string message, string closeButtonText, string instruction, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dialog = Dialog(title, message);
        dialog.PrimaryButtonText = "記録しました";
        dialog.CloseButtonText = closeButtonText;
        var code = new TextBox
        {
            Text = recoveryCode, IsReadOnly = true, IsSpellCheckEnabled = false, TextWrapping = TextWrapping.Wrap,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"), FontSize = 18
        };
        AutomationProperties.SetAutomationId(code, "RecoveryCodeValue");
        AutomationProperties.SetName(code, "回復コード");
        dialog.Content = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = instruction, TextWrapping = TextWrapping.Wrap },
                code
            }
        };
        return await ShowAsync(dialog, result => result == ContentDialogResult.Primary, cancellationToken);
    }

    internal ContentDialog Dialog(string title, string message)
    {
        var root = _getRoot() ?? throw new InvalidOperationException("画面を準備できませんでした。");
        return new ContentDialog
        {
            XamlRoot = root,
            Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["DefaultContentDialogStyle"],
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
        };
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reactor", "REACTOR_DIALOG_001", Justification = "The window closing guard and native PDF preview must await the same serialized WinUI dialog.")]
    internal static async ValueTask<T> ShowAsync<T>(ContentDialog dialog, Func<ContentDialogResult, T> selector, CancellationToken cancellationToken)
    {
        await DialogGate.WaitAsync(cancellationToken);
        var dispatcher = dialog.DispatcherQueue;
        using var registration = cancellationToken.Register(() => dispatcher.TryEnqueue(dialog.Hide));
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await dialog.ShowAsync().AsTask();
            cancellationToken.ThrowIfCancellationRequested();
            return selector(result);
        }
        finally { DialogGate.Release(); }
    }
}
