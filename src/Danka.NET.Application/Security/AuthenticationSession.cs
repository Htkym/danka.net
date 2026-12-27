using Danka.NET.Application.Common;
using Danka.NET.Domain.Records;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Danka.NET.Application.Security;

/// <summary>Owns one interactive session. Background backup does not impersonate this session.</summary>
public sealed class AuthenticationSession : IAuthenticationSession, IDisposable
{
    private readonly object gate = new();
    private readonly IAuthenticationGateway gateway;
    private readonly TimeProvider clock;
    private TimeSpan idleTimeout;
    private readonly bool fixedIdleTimeout;
    private readonly ITimer timer;
    private readonly ILogger<AuthenticationSession> logger;
    private long notificationFailureCount;
    private CancellationTokenSource? cancellation;
    private UserAccess? user;
    private Guid sessionId;
    private long generation;
    private long lastActivity;
    private long protectionSettingsRevision;
    private bool disposed;

    public AuthenticationSession(IAuthenticationGateway gateway, TimeProvider? timeProvider = null, TimeSpan? idleTimeout = null, ILogger<AuthenticationSession>? logger = null)
    {
        this.gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        this.logger = logger ?? NullLogger<AuthenticationSession>.Instance;
        clock = timeProvider ?? TimeProvider.System;
        this.idleTimeout = idleTimeout ?? TimeSpan.FromMinutes(10);
        fixedIdleTimeout = idleTimeout is not null;
        if (this.idleTimeout < TimeSpan.FromMinutes(1) || this.idleTimeout > TimeSpan.FromDays(1)) throw new ArgumentOutOfRangeException(nameof(idleTimeout));
        timer = clock.CreateTimer(_ => ExpireIfIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public event EventHandler? Changed;
    public long NotificationFailureCount => Interlocked.Read(ref notificationFailureCount);
    public UserAccess? Current { get { ExpireIfIdle(); lock (gate) return user; } }

    public ValueTask<UserAccess> SignInAsync(string loginName, string password, CancellationToken cancellationToken = default) =>
        SignInCoreAsync(token => gateway.AuthenticateAsync(loginName, password, token),
            "利用者名またはパスワードを確認してください。しばらく待ってから再度お試しください。", cancellationToken);

    public ValueTask<UserAccess> SignInAutomaticallyAsync(CancellationToken cancellationToken = default) =>
        SignInCoreAsync(gateway.AuthenticateAutomaticallyAsync,
            "自動でログインできる有効な管理者が見つかりません。利用者名とパスワードでログインしてください。", cancellationToken);

    private async ValueTask<UserAccess> SignInCoreAsync(Func<CancellationToken, ValueTask<UserAccess?>> authenticate, string failureMessage, CancellationToken cancellationToken)
    {
        long attempt;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (user is not null) throw new UseCaseException("ALREADY_AUTHENTICATED", "利用者を切り替える前にロックしてください。");
            attempt = ++generation;
        }
        var authenticated = await authenticate(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (authenticated is null || authenticated.Status != UserStatus.Active || authenticated.UserId == Guid.Empty || authenticated.SecurityVersion < 1 || !Enum.IsDefined(authenticated.Role))
            throw new UseCaseException("AUTH_FAILED", failureMessage);
        if (authenticated.AutoLockMinutes is < 1 or > 1440)
            throw new UseCaseException("AUTH_FAILED", "自動ロック設定を確認できません。管理者に連絡してください。");
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (generation != attempt) throw Expired();
            var lifetime = new CancellationTokenSource();
            try { gateway.StartSession(lifetime.Token); }
            catch { lifetime.Dispose(); throw; }
            user = authenticated;
            if (!fixedIdleTimeout) idleTimeout = TimeSpan.FromMinutes(authenticated.AutoLockMinutes);
            protectionSettingsRevision = authenticated.ProtectionSettingsRevision;
            sessionId = Guid.NewGuid();
            cancellation = lifetime;
            lastActivity = clock.GetTimestamp();
            timer.Change(this.idleTimeout, Timeout.InfiniteTimeSpan);
        }
        NotifyChanged();
        return authenticated;
    }

    public SessionLease Capture(Permission permission)
    {
        ExpireIfIdle();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (user is null) throw new UseCaseException("AUTH_REQUIRED", "ログインしてください。");
            if (!RolePermissions.Allows(user.Role, permission)) throw Denied();
            return new SessionLease(sessionId, user, cancellation!.Token);
        }
    }

    public void EnsureCurrent(SessionLease lease)
    {
        ExpireIfIdle();
        lock (gate) ValidateLease(lease);
    }

    internal T Commit<T>(SessionLease lease, Permission permission, UserAccess? latestUser, Func<T> commit)
    {
        ArgumentNullException.ThrowIfNull(commit);
        ExpireIfIdle();
        CancellationTokenSource? invalidated;
        lock (gate)
        {
            ValidateLease(lease);
            if (latestUser is null || latestUser.UserId != user!.UserId || latestUser.Status != UserStatus.Active || latestUser.SecurityVersion != user.SecurityVersion || latestUser.Role != user.Role)
                invalidated = DetachSessionLocked(dispose: false);
            else
            {
                if (!RolePermissions.Allows(latestUser.Role, permission)) throw Denied();
                // Only a short synchronous database commit/file promotion belongs in this callback.
                return commit();
            }
        }
        NotifyEnded(invalidated, changed: true);
        throw Expired();
    }

    internal void CommitPasswordChange(SessionLease lease, UserAccess? actor, long newVersion, Action commit)
    {
        Commit(lease, Permission.Read, actor, () =>
        {
            if (newVersion != checked(lease.User.SecurityVersion + 1)) throw Expired();
            var updated = lease.User with { SecurityVersion = newVersion };
            commit();
            user = updated;
            return true;
        });
        NotifyChanged();
    }

    public TimeSpan? TimeUntilLock
    {
        get
        {
            ExpireIfIdle();
            lock (gate) return user is null ? null : idleTimeout - clock.GetElapsedTime(lastActivity);
        }
    }

    public void RecordActivity()
    {
        ExpireIfIdle();
        lock (gate)
        {
            if (disposed || user is null) return;
            lastActivity = clock.GetTimestamp();
            timer.Change(idleTimeout, Timeout.InfiniteTimeSpan);
        }
    }

    public void Lock() => EndSession(onlyIfIdle: false);

    /// <summary>Ends only the session that submitted a committed security change.</summary>
    internal void InvalidateIfCurrent(SessionLease lease)
    {
        CancellationTokenSource? previous;
        lock (gate)
        {
            if (disposed || user is null || sessionId != lease.SessionId || user != lease.User || cancellation?.Token != lease.CancellationToken) return;
            previous = DetachSessionLocked(dispose: false);
        }
        NotifyEnded(previous, changed: true);
    }

    internal void SetIdleTimeoutIfCurrent(SessionLease lease, long settingsRevision, int minutes)
    {
        if (minutes is < 1 or > 1440) throw new ArgumentOutOfRangeException(nameof(minutes));
        if (settingsRevision < 0) throw new ArgumentOutOfRangeException(nameof(settingsRevision));
        CancellationTokenSource? expired = null;
        lock (gate)
        {
            if (disposed || user is null || sessionId != lease.SessionId || user != lease.User || cancellation?.Token != lease.CancellationToken) return;
            if (settingsRevision < protectionSettingsRevision) return;
            protectionSettingsRevision = settingsRevision;
            idleTimeout = TimeSpan.FromMinutes(minutes);
            var remaining = idleTimeout - clock.GetElapsedTime(lastActivity);
            if (remaining <= TimeSpan.Zero) expired = DetachSessionLocked(dispose: false);
            else timer.Change(remaining, Timeout.InfiniteTimeSpan);
        }
        if (expired is not null) NotifyEnded(expired, changed: true);
    }

    private void ExpireIfIdle() => EndSession(onlyIfIdle: true);

    private void EndSession(bool onlyIfIdle, bool dispose = false)
    {
        CancellationTokenSource? previous;
        bool changed;
        lock (gate)
        {
            if (disposed || (onlyIfIdle && (user is null || clock.GetElapsedTime(lastActivity) < idleTimeout))) return;
            changed = user is not null;
            previous = DetachSessionLocked(dispose);
        }
        NotifyEnded(previous, changed);
    }

    private CancellationTokenSource? DetachSessionLocked(bool dispose)
    {
        generation++;
        var previous = cancellation;
        cancellation = null;
        user = null;
        sessionId = Guid.Empty;
        if (dispose) { disposed = true; timer.Dispose(); }
        else timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        return previous;
    }

    private void NotifyEnded(CancellationTokenSource? previous, bool changed)
    {
        try { previous?.Cancel(); }
        catch (Exception) { RecordNotificationFailure(); }
        finally { previous?.Dispose(); if (changed) NotifyChanged(); }
    }

    private void NotifyChanged()
    {
        if (Changed is not { } handlers) return;
        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try { handler(this, EventArgs.Empty); }
            catch (Exception) { RecordNotificationFailure(); }
        }
    }

    private void RecordNotificationFailure()
    {
        Interlocked.Increment(ref notificationFailureCount);
        // Do not log subscriber exceptions, which may contain private UI text.
        try { logger.LogError(new EventId(1001, "SessionNotificationFailed"), "SESSION_NOTIFICATION_FAILED"); }
        catch (Exception) { /* A failing diagnostic sink must not escape a timer callback. */ }
    }

    private void ValidateLease(SessionLease lease)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (user is null || clock.GetElapsedTime(lastActivity) >= idleTimeout || lease.SessionId != sessionId || lease.User != user || lease.CancellationToken != cancellation!.Token || lease.CancellationToken.IsCancellationRequested)
            throw Expired();
    }

    public void Dispose() => EndSession(onlyIfIdle: false, dispose: true);

    private static UseCaseException Expired() => new("SESSION_EXPIRED", "セッションが変更されました。もう一度ログインしてください。");
    private static UseCaseException Denied() => new("ACCESS_DENIED", "この操作を実行する権限がありません。");
}
