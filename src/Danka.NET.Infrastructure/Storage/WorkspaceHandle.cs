using Danka.NET.Infrastructure.Protection;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Owns the selected workspace lock and keys. Dispose after all database/file operations have ended.</summary>
public sealed class WorkspaceHandle : IDisposable
{
    private readonly FileStream ownership;
    private bool disposed;
    internal DatasetKeys Keys { get; }
    public string DirectoryPath { get; }
    public string GenerationDirectory { get; }
    public Guid DatasetId => Keys.DatasetId;
    public Guid InstallationId { get; }
    public Guid GenerationId { get; }
    public EncryptedDatasetDatabase Database { get; }

    internal WorkspaceHandle(string directory, string generationDirectory, WorkspacePointer pointer, DatasetKeys keys, FileStream ownership, TimeProvider clock)
    {
        DirectoryPath = directory; GenerationDirectory = generationDirectory; Keys = keys; this.ownership = ownership;
        InstallationId = pointer.InstallationId; GenerationId = pointer.GenerationId;
        Database = new(Path.Combine(generationDirectory, "dataset.db"), keys, clock);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Keys.Dispose(); ownership.Dispose();
    }

    public override string ToString() => nameof(WorkspaceHandle);
}
