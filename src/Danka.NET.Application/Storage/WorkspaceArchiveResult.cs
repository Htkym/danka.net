namespace Danka.NET.Application.Storage;

public sealed record WorkspaceArchiveResult(Guid ArchiveId, Guid DatasetId, long SnapshotContentSequence, long BytesWritten, string? VerificationJson = null);
