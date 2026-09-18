namespace Danka.NET.Domain.Records;

public sealed class ProtectionSettings : Entity
{
    public int Singleton { get; set; } = 1;
    public string? BackupTarget { get; set; }
    public int BackupIntervalMinutes { get; set; } = 60;
    public int RetainedBackupCount { get; set; } = 10;
    public int AutoLockMinutes { get; set; } = 10;
    public Guid RecoveryKeyId { get; set; }
    public DateTimeOffset? LastRecoveryVerifiedAtUtc { get; set; }
}
