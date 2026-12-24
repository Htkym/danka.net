using Danka.NET.Application.Security;

namespace Danka.NET.UI.WinUI;

internal sealed class SessionGuard(IAuthenticationSession session, SessionLease owner, CancellationToken lifetime)
{
    public void EnsureActive(CancellationToken token)
    {
        lifetime.ThrowIfCancellationRequested();
        token.ThrowIfCancellationRequested();
        session.EnsureCurrent(owner);
    }

    public async Task<T> SendAsync<T>(Permission permission, Func<CancellationToken, ValueTask<T>> send, CancellationToken token)
    {
        EnsureActive(token);
        var lease = session.Capture(permission);
        session.EnsureCurrent(owner);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime, lease.CancellationToken);
        var result = await send(linked.Token);
        try
        {
            EnsureActive(linked.Token);
            session.EnsureCurrent(lease);
            return result;
        }
        catch
        {
            (result as IDisposable)?.Dispose();
            throw;
        }
    }
}

internal sealed class PendingOperation
{
    private object? input;
    private Guid id;

    public Guid For<T>(T snapshot, Func<T, T, bool>? matches = null) where T : notnull
    {
        if (input is not T prior || !(matches?.Invoke(prior, snapshot) ?? EqualityComparer<T>.Default.Equals(prior, snapshot)))
        {
            input = snapshot;
            id = Guid.NewGuid();
        }
        return id;
    }

    public void Clear() => input = null;
}
