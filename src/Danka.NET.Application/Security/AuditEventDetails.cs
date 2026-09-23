using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Security;

public sealed record AuditEventDetails(long Sequence, DateTimeOffset OccurredAtUtc, ActorKind ActorKind,
    Guid? ActorUserId, string EntityType, Guid EntityId, string Action, string? Reason, string ChangesJson);
