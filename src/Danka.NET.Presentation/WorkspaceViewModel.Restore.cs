using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Storage;
using Zen.Mvvm;

namespace Danka.NET.Presentation;

public sealed partial class WorkspaceViewModel
{
    [Observable] public partial string RestoreArchivePath { get; set; }
    [Observable] public partial string RestoreRecoveryCode { get; set; }
    [Observable] public partial string RestoreAdministratorLogin { get; set; }
    [Observable] public partial string RestoreAdministratorPassword { get; set; }
    [Observable] public partial string RestoreAdministratorPasswordConfirmation { get; set; }
    [Observable] public partial string RestoreReason { get; set; }
    [Observable] public partial bool RestoreReplaceExisting { get; set; }
    [Observable] public partial string RestoreExistingAdministratorLogin { get; set; }
    [Observable] public partial string RestoreExistingAdministratorPassword { get; set; }

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task ChooseRestoreArchiveAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        var archive = await _interaction.ChooseArchiveAsync(token);
        token.ThrowIfCancellationRequested();
        if (archive is not null) RestoreArchivePath = archive;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task RestoreWorkspaceAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        try
        {
            if (string.IsNullOrWhiteSpace(WorkspaceDirectory)) throw new UseCaseException("VALIDATION_FAILED", "復旧先フォルダーを選択してください。");
            if (string.IsNullOrWhiteSpace(RestoreArchivePath)) throw new UseCaseException("VALIDATION_FAILED", "復旧するアーカイブを選択してください。");
            if (RestoreAdministratorPassword != RestoreAdministratorPasswordConfirmation) throw new UseCaseException("VALIDATION_FAILED", "新しい管理者パスワードの確認が一致しません。");
            if (RestoreReplaceExisting && (string.IsNullOrWhiteSpace(RestoreExistingAdministratorLogin) || string.IsNullOrWhiteSpace(RestoreExistingAdministratorPassword)))
                throw new UseCaseException("VALIDATION_FAILED", "既存の保存先を置き換えるには、現在の管理者資格情報を入力してください。");
            if (!await _interaction.ConfirmAsync("保存先を復旧しますか。", "復旧先の内容は置き換えられることがあります。アーカイブ、復旧先、新しい管理者資格情報を確認してから開始してください。", token)) return;
            ClearError();
            var setup = new WorkspaceRestoreSetup(RestoreArchivePath, RestoreRecoveryCode, RestoreAdministratorLogin, RestoreAdministratorPassword,
                RestoreReason, RestoreReplaceExisting, RestoreReplaceExisting ? RestoreExistingAdministratorLogin : null,
                RestoreReplaceExisting ? RestoreExistingAdministratorPassword : null);
            var result = await _application.SendAsync(new RestoreWorkspace(WorkspaceDirectory, setup, ConfirmRestoredRecoveryCodeAsync), token);
            IsWorkspaceOpen = _lifecycle.IsOpen;
            NeedsUpgrade = false;
            UpdateVisibility();
            StatusText = "保存先を復旧しました。管理者としてログインしてください。";
            LoginName = RestoreAdministratorLogin;
            RememberWorkspace();
            ClearRestoreSecrets();
            if (!result.RecoveryCodeAcknowledged)
            {
                _pendingRecoveryCode = result.RecoveryCode;
                HasPendingRecoveryCode = true;
                await ShowRecoveryCodeCoreAsync(token);
            }
            await SignInIfSkippedAsync(token);
        }
        finally { ClearRestoreSecrets(); }
    }, cancellationToken);

    private async ValueTask<bool> ConfirmRestoredRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<Task<bool>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatchGate = new object();
        using var registration = cancellationToken.Register(() => { lock (dispatchGate) completion.TrySetCanceled(cancellationToken); });
        try
        {
            _dispatcher.Post(() =>
            {
                lock (dispatchGate)
                {
                    if (completion.Task.IsCompleted) return;
                    try { completion.TrySetResult(_interaction.ConfirmRestoredRecoveryCodeAsync(recoveryCode, cancellationToken).AsTask()); }
                    catch (Exception error) { completion.TrySetException(error); }
                }
            });
        }
        catch (Exception error) { completion.TrySetException(error); }
        // Before dispatch, cancellation releases the worker. Once a dialog starts, await its actual termination.
        var dialog = await completion.Task.ConfigureAwait(false);
        return await dialog.ConfigureAwait(false);
    }

    private void ClearRestoreSecrets()
    {
        RestoreRecoveryCode = string.Empty;
        RestoreAdministratorPassword = string.Empty;
        RestoreAdministratorPasswordConfirmation = string.Empty;
        RestoreExistingAdministratorPassword = string.Empty;
    }
}
