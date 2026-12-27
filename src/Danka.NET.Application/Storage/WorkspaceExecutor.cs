using System.Security.Cryptography;
using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Storage;

/// <summary>Application-only write boundary. Request DTOs must not contain credentials or keys.</summary>
internal sealed class WorkspaceExecutor(IWorkspaceTransactionFactory factory, AuthenticationSession session, TimeProvider clock)
{
    internal async ValueTask<TResult> ReadAsync<TResult>(Permission permission, Func<IReadOnlyWorkspaceTransaction, CancellationToken, ValueTask<TResult>> read, CancellationToken cancellationToken)
    {
        var lease = session.Capture(permission);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        await using var transaction = await factory.BeginReadAsync(lease.User.UserId, token).ConfigureAwait(false);
        session.Commit(lease, permission, transaction.Actor, static () => true);
        var result = await read(transaction, token).ConfigureAwait(false);
        var actor = await transaction.FinishAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return session.Commit(lease, permission, actor, () => result);
    }

    internal async ValueTask<TResult> ExecuteAsync<TRequest, TResult>(Guid operationId, string operationKind, Permission permission,
        TRequest request, Func<WorkspaceOperation, TRequest, CancellationToken, ValueTask<TResult>> execute, CancellationToken cancellationToken,
        Action<TResult>? afterCommit = null, Func<CancellationToken, ValueTask>? prepare = null)
        where TRequest : notnull where TResult : notnull
    {
        var lease = session.Capture(permission);
        if (operationId == Guid.Empty) throw new UseCaseException("OPERATION_INVALID", "保存要求を作り直してください。");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        // Callers validate raw UTF-16 first; JSON must not replace an invalid surrogate before validation.
        // Freeze before the first await: later UI edits cannot change an already submitted request.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request);
        TRequest frozen;
        string digest;
        try
        {
            if (bytes.Length > 1024 * 1024) throw new UseCaseException("INPUT_TOO_LARGE", "一度に保存する入力が大きすぎます。");
            digest = Convert.ToHexString(SHA256.HashData(bytes));
            frozen = JsonSerializer.Deserialize<TRequest>(bytes) ?? throw new InvalidOperationException("Request snapshot is empty.");
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }

        if (prepare is not null)
        {
            var recorded = await ReadAsync(permission, (read, ct) => read.FindReceiptAsync(operationId, ct), token).ConfigureAwait(false);
            if (recorded is null) await prepare(token).ConfigureAwait(false);
            session.EnsureCurrent(lease);
        }
        await using var transaction = await factory.BeginAsync(token).ConfigureAwait(false);
        var actor = await transaction.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
        session.Commit(lease, permission, actor, static () => true);
        var receipt = await transaction.FindReceiptAsync(operationId, token).ConfigureAwait(false);
        if (receipt is not null)
        {
            if (receipt.ActorUserId != lease.User.UserId || receipt.OperationKind != operationKind || receipt.RequestDigest != digest)
                throw new UseCaseException("OPERATION_MISMATCH", "同じ保存要求の識別子に異なる内容が指定されています。入力を確認してください。");
            var original = JsonSerializer.Deserialize<TResult>(receipt.ResultReferenceJson)
                ?? throw new UseCaseException("DATASET_INVALID", "保存済みの操作結果を確認できません。");
            token.ThrowIfCancellationRequested();
            return session.Commit(lease, permission, actor, () => original);
        }

        var operation = new WorkspaceOperation(transaction, lease.User.UserId, operationId, clock.GetUtcNow());
        var result = await execute(operation, frozen, token).ConfigureAwait(false);
        if (operation.Audits.Count == 0) throw new InvalidOperationException("A write requires an audit entry.");
        // Read from the same database transaction, never from a caller-provided/cached role.
        actor = await transaction.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
        receipt = new OperationReceipt
        {
            OperationId = operationId, ActorUserId = lease.User.UserId, OperationKind = operationKind, RequestDigest = digest,
            ResultReferenceJson = JsonSerializer.Serialize(result), CommittedAtUtc = clock.GetUtcNow()
        };
        var committed = session.Commit(lease, permission, actor, () =>
        {
            token.ThrowIfCancellationRequested();
            transaction.Commit(receipt, operation.Audits, token);
            return result;
        });
        afterCommit?.Invoke(committed);
        return committed;
    }
}
