namespace Danka.NET.Presentation;

public interface IWorkspaceInteraction
{
    ValueTask<string?> ChooseDirectoryAsync(CancellationToken cancellationToken);
    ValueTask<string?> ChooseArchiveAsync(CancellationToken cancellationToken);
    ValueTask<UnsavedDecision> ConfirmUnsavedAsync(bool canSave, CancellationToken cancellationToken);
    ValueTask<bool> ConfirmAsync(string title, string message, CancellationToken cancellationToken);
    ValueTask<bool> ShowRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken);
    ValueTask<bool> ConfirmRestoredRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("復旧した回復コードの確認画面を利用できません。");
}
