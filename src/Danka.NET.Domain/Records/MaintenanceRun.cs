namespace Danka.NET.Domain.Records;

public sealed class MaintenanceRun : Entity
{
    public MaintenanceKind Kind { get; set; }
    public MaintenanceTrigger TriggerKind { get; set; }
    public long SnapshotSequence { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? FinishedAtUtc { get; set; }
    public MaintenanceStatus Status { get; set; }
    public string? OutputReference { get; set; }
    public string? VerificationJson { get; set; }
    public string? ErrorCode { get; set; }
}
