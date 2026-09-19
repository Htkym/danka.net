namespace Danka.NET.Infrastructure.Storage;

internal sealed record WorkspacePointer(int FormatVersion, Guid InstallationId, Guid DatasetId, Guid GenerationId);
