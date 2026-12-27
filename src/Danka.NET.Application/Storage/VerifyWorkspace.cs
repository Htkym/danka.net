using Danka.NET.Application.Security;
using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed record VerifyRecoveryCode(string Code) : IQuery<bool>
{
    public override string ToString() => nameof(VerifyRecoveryCode);
}

public sealed record VerifyIntegrity : IQuery<int>;

[Handler]
public sealed class VerifyRecoveryCodeHandler(WorkspaceProtectionService service) : IQueryHandler<VerifyRecoveryCode, bool>
{
    public ValueTask<bool> HandleAsync(VerifyRecoveryCode request, CancellationToken cancellationToken) =>
        service.VerifyRecoveryCodeAsync(request.Code, cancellationToken);
}

[Handler]
public sealed class VerifyIntegrityHandler(WorkspaceProtectionService service) : IQueryHandler<VerifyIntegrity, int>
{
    public ValueTask<int> HandleAsync(VerifyIntegrity request, CancellationToken cancellationToken) =>
        service.VerifyIntegrityAsync(cancellationToken);
}

public sealed partial class WorkspaceProtectionService
{
    public ValueTask<bool> VerifyRecoveryCodeAsync(string code, CancellationToken cancellationToken = default) =>
        CheckAsync(ct => lifecycle.VerifyRecoveryCodeAsync(code, ct), cancellationToken);

    public ValueTask<int> VerifyIntegrityAsync(CancellationToken cancellationToken = default) =>
        CheckAsync(lifecycle.VerifyIntegrityAsync, cancellationToken);

    private async ValueTask<T> CheckAsync<T>(Func<CancellationToken, ValueTask<T>> check, CancellationToken cancellationToken)
    {
        var lease = session.Capture(Permission.BackupOrRestore);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        await archiveGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await VerifyAccessAsync().ConfigureAwait(false);
            var result = await check(token).ConfigureAwait(false);
            await VerifyAccessAsync().ConfigureAwait(false);
            return result;
        }
        finally { archiveGate.Release(); }

        async ValueTask VerifyAccessAsync()
        {
            await using var read = await transactions.BeginReadAsync(lease.User.UserId, token).ConfigureAwait(false);
            session.Commit(lease, Permission.BackupOrRestore, read.Actor, static () => true);
        }
    }
}
