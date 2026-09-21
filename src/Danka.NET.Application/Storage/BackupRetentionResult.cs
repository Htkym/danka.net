namespace Danka.NET.Application.Storage;

public sealed record BackupRetentionResult(IReadOnlyList<Guid> DeletedRunIds, string? WarningCode = null);
