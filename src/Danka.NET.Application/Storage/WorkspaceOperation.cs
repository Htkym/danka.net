using System.Text.Json;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Storage;

internal sealed class WorkspaceOperation(IWorkspaceTransaction transaction, Guid actorId, Guid operationId, DateTimeOffset time)
{
    internal bool IsAutoSave { get; } = AutoSaveScope.IsActive;
    internal IWorkspaceTransaction Transaction => transaction;
    internal Guid ActorId => actorId;
    internal DateTimeOffset Time => time;
    internal long ResultContentSequence => checked(transaction.ContentChangeSequence + 1);
    internal List<AuditEvent> Audits { get; } = [];

    internal void Audit<T>(string entityType, Guid entityId, string action, T changes)
    {
        if (string.IsNullOrWhiteSpace(entityType) || entityId == Guid.Empty || string.IsNullOrWhiteSpace(action))
            throw new InvalidOperationException("An audit requires an entity and an action.");
        Audits.Add(new AuditEvent
        {
            Id = Guid.NewGuid(), ActorKind = ActorKind.User, ActorUserId = actorId, OperationId = operationId,
            OccurredAtUtc = time, EntityType = entityType, EntityId = entityId, Action = action,
            BeforeAfterJson = IsAutoSave && action == "Update"
                ? JsonSerializer.Serialize(new { formatVersion = 1, autoSave = true, changes })
                : JsonSerializer.Serialize(new { formatVersion = 1, changes })
        });
    }
}
