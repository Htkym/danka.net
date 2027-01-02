using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Ledger;

internal static class LedgerRelations
{
    internal static async ValueTask ApplyAsync<TInput, TEntity>(WorkspaceOperation operation, IReadOnlyList<TInput> inputs,
        IReadOnlyList<TEntity> existing, Func<TInput, Guid> getId, Func<TInput, CancellationToken, ValueTask> validate,
        Func<TInput, TEntity> create, Action<TEntity, TInput> update, Action<TEntity> add, Action requireRemovalPermission,
        CancellationToken token, Func<TEntity, CancellationToken, ValueTask>? beforeRemove = null)
        where TEntity : SoftDeletableEntity
    {
        var ids = inputs.Select(getId).ToHashSet();
        if (ids.Contains(Guid.Empty) || ids.Count != inputs.Count) throw Invalid();
        var originals = existing.ToDictionary(value => value.Id);
        foreach (var row in existing.Where(row => !ids.Contains(row.Id)))
        {
            requireRemovalPermission();
            if (operation.IsAutoSave)
                throw new UseCaseException("CONFIRMATION_REQUIRED", "関係を解除するには、変更内容を確認して保存してください。");
            if (beforeRemove is not null) await beforeRemove(row, token).ConfigureAwait(false);
            operation.Audit(typeof(TEntity).Name, row.Id, "RemoveRelation", new { before = row, after = new { IsDeleted = true } });
            row.IsDeleted = true; row.DeletedAtUtc = operation.Time; row.DeletedByUserId = operation.ActorId; row.DeleteReason = null;
        }
        foreach (var input in inputs)
        {
            token.ThrowIfCancellationRequested();
            await validate(input, token).ConfigureAwait(false);
            if (originals.TryGetValue(getId(input), out var row))
            {
                var before = JsonSerializer.SerializeToElement(row);
                update(row, input);
                var after = JsonSerializer.SerializeToElement(row);
                if (!JsonElement.DeepEquals(before, after))
                    operation.Audit(typeof(TEntity).Name, row.Id, "UpdateRelation", new { before, after });
            }
            else
            {
                row = create(input); add(row);
                operation.Audit(typeof(TEntity).Name, row.Id, "CreateRelation", row);
            }
        }
    }

    internal const string InvalidMessage = "関連する記録の識別子・重複・状態を確認してください。";
    internal static UseCaseException Invalid() => new("REFERENCE_INVALID", InvalidMessage);
}
