namespace Danka.NET.Application.Storage;

public interface IWorkspaceLifecycle
{
    ValueTask<bool> VerifyRecoveryCodeAsync(string recoveryCode, CancellationToken cancellationToken);
    ValueTask<int> VerifyIntegrityAsync(CancellationToken cancellationToken);
    bool IsOpen { get; }
    bool IsDemo { get; }
    ValueTask<WorkspaceCreationResult> CreateAsync(string directory, WorkspaceSetup setup, CancellationToken cancellationToken = default);
    ValueTask OpenAsync(string directory, CancellationToken cancellationToken = default);
    ValueTask UpgradeAsync(string directory, string administratorLogin, string administratorPassword, CancellationToken cancellationToken = default);
    ValueTask<WorkspaceCreationResult> RestoreAsync(string directory, WorkspaceRestoreSetup setup, CancellationToken cancellationToken = default,
        Func<string, CancellationToken, ValueTask<bool>>? confirmRecoveryCode = null);
}
