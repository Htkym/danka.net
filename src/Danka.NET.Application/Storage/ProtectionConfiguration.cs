namespace Danka.NET.Application.Storage;

public sealed record ProtectionConfiguration(Guid Id, long Revision, string? BackupDirectory, int BackupIntervalMinutes, int RetainedBackupCount,
    int AutoLockMinutes);
