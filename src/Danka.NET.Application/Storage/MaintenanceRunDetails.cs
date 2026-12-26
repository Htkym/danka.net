using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Storage;

public sealed record MaintenanceRunDetails(Guid Id, MaintenanceKind Kind, MaintenanceTrigger Trigger, MaintenanceStatus Status,
    long SnapshotSequence, DateTimeOffset StartedAtUtc, DateTimeOffset? FinishedAtUtc, string? OutputReference, string? ErrorCode, string? VerificationJson = null);
