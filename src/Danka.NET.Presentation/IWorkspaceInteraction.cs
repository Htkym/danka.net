namespace Danka.NET.Presentation;

public interface IWorkspaceInteraction
{
    ValueTask<string?> ChooseDirectoryAsync(CancellationToken cancellationToken);
    ValueTask<UnsavedDecision> ConfirmUnsavedAsync(bool canSave, CancellationToken cancellationToken);
    ValueTask<bool> ConfirmAsync(string title, string message, CancellationToken cancellationToken);
    ValueTask<bool> ShowRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken);
}
