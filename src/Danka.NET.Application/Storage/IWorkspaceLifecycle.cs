namespace Danka.NET.Application.Storage;

public interface IWorkspaceLifecycle
{
    bool IsOpen { get; }
    bool IsDemo { get; }
    ValueTask<WorkspaceCreationResult> CreateAsync(string directory, WorkspaceSetup setup, CancellationToken cancellationToken = default);
    ValueTask OpenAsync(string directory, CancellationToken cancellationToken = default);
}
