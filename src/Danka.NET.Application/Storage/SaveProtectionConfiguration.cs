using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed record SaveProtectionConfiguration(Guid OperationId, long ExpectedRevision, string? BackupDirectory,
    int BackupIntervalMinutes, int RetainedBackupCount, int AutoLockMinutes, string Reason) : ICommand<ProtectionConfiguration>;
