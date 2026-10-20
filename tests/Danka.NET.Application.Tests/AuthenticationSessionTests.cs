using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Microsoft.Extensions.Time.Testing;

namespace Danka.NET.Application.Tests;

public sealed class AuthenticationSessionTests
{
    [Theory, Trait("Acceptance", "T-AUTH-02")]
    [InlineData(UserRole.Viewer, Permission.Read, true)]
    [InlineData(UserRole.Viewer, Permission.ExportVisitorGuide, false)]
    [InlineData(UserRole.Editor, Permission.ExportMemorialCsv, true)]
    [InlineData(UserRole.Editor, Permission.PublishMap, false)]
    [InlineData(UserRole.Administrator, Permission.BackupOrRestore, true)]
    [InlineData((UserRole)99, Permission.Read, false)]
    [InlineData(UserRole.Administrator, (Permission)99, false)]
    public void RoleMatrixDeniesUnknownValues(UserRole role, Permission permission, bool allowed) =>
        Assert.Equal(allowed, RolePermissions.Allows(role, permission));

    [Fact, Trait("Acceptance", "T-AUTH-01"), Trait("Acceptance", "T-AUTH-04")]
    public async Task LockCancelsLeasesAndReloginDoesNotReactivateThem()
    {
        var gateway = new Gateway();
        using var session = new AuthenticationSession(gateway);
        Assert.Throws<UseCaseException>(() => session.Capture(Permission.Read));
        await session.SignInAsync("fixture", "fixture");
        var first = session.Capture(Permission.Read);
        session.Lock();
        Assert.Null(session.Current);
        Assert.True(first.CancellationToken.IsCancellationRequested);
        await session.SignInAsync("fixture", "fixture");
        Assert.Throws<UseCaseException>(() => session.EnsureCurrent(first));
        session.EnsureCurrent(session.Capture(Permission.Read));
    }

    [Fact, Trait("Acceptance", "T-AUTH-04")]
    public async Task InactivityUsesVirtualTimeAndActivityReschedulesTheLock()
    {
        var clock = new FakeTimeProvider();
        using var session = new AuthenticationSession(new Gateway(), clock, TimeSpan.FromMinutes(2));
        await session.SignInAsync("fixture", "fixture");
        var lease = session.Capture(Permission.Read);
        clock.Advance(TimeSpan.FromSeconds(90)); session.RecordActivity();
        clock.Advance(TimeSpan.FromSeconds(90)); Assert.NotNull(session.Current);
        clock.Advance(TimeSpan.FromSeconds(31)); Assert.Null(session.Current);
        Assert.True(lease.CancellationToken.IsCancellationRequested);
    }

    [Fact, Trait("Acceptance", "T-AUTH-04")]
    public async Task ConfiguredTimeoutAppliesOnSignInAndShorteningExpiresTheOriginalSession()
    {
        var clock = new FakeTimeProvider();
        using var session = new AuthenticationSession(new Gateway(access: Gateway.Access() with { AutoLockMinutes = 3 }), clock);
        await session.SignInAsync("fixture", "fixture");
        var lease = session.Capture(Permission.Read);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.NotNull(session.Current);
        session.SetIdleTimeoutIfCurrent(lease, 1, 1);
        Assert.Null(session.Current);
        Assert.True(lease.CancellationToken.IsCancellationRequested);

        await session.SignInAsync("fixture", "fixture");
        var newer = session.Capture(Permission.Read);
        session.SetIdleTimeoutIfCurrent(lease, 1, 1);
        clock.Advance(TimeSpan.FromMinutes(2));
        session.RecordActivity();
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.NotNull(session.Current);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(session.Current);
        Assert.True(newer.CancellationToken.IsCancellationRequested);
    }

    [Fact, Trait("Acceptance", "T-AUTH-04")]
    public async Task OlderConfigurationCompletionCannotOverrideNewerTimeout()
    {
        var clock = new FakeTimeProvider();
        using var session = new AuthenticationSession(new Gateway(), clock);
        await session.SignInAsync("fixture", "fixture");
        var lease = session.Capture(Permission.Read);
        session.SetIdleTimeoutIfCurrent(lease, 3, 1);
        session.SetIdleTimeoutIfCurrent(lease, 2, 60);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(session.Current);
    }

    [Fact, Trait("Acceptance", "T-AUTH-05")]
    public async Task LockDuringCredentialVerificationPreventsLateLoginFromUnlocking()
    {
        var pending = new TaskCompletionSource<UserAccess?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session = new AuthenticationSession(new Gateway(pending.Task));
        var login = session.SignInAsync("fixture", "fixture").AsTask();
        session.Lock();
        pending.SetResult(Gateway.Access());
        Assert.Equal("SESSION_EXPIRED", (await Assert.ThrowsAsync<UseCaseException>(() => login)).Code);
        Assert.Null(session.Current);
    }

    [Fact, Trait("Acceptance", "T-AUTH-06")]
    public async Task CommitRejectsChangedPermissionsOrForgedLeaseWithoutInvokingOutput()
    {
        var gateway = new Gateway();
        using var session = new AuthenticationSession(gateway);
        await session.SignInAsync("fixture", "fixture");
        var lease = session.Capture(Permission.ExportVisitorGuide);
        var called = false;
        foreach (var changed in new[] { lease.User with { Role = UserRole.Viewer }, lease.User with { Status = UserStatus.Disabled }, lease.User with { SecurityVersion = 2 } })
        {
            Assert.Throws<UseCaseException>(() => session.Commit(lease, Permission.ExportVisitorGuide, changed, () => called = true));
            Assert.Null(session.Current);
            Assert.True(lease.CancellationToken.IsCancellationRequested);
            await session.SignInAsync("fixture", "fixture");
            lease = session.Capture(Permission.ExportVisitorGuide);
        }
        Assert.Throws<UseCaseException>(() => session.EnsureCurrent(lease with { User = lease.User with { Role = UserRole.Administrator } }));
        Assert.False(called);
        Assert.True(session.Commit(lease, Permission.ExportVisitorGuide, lease.User, () => true));
    }

    [Fact, Trait("Acceptance", "T-AUTH-06")]
    public async Task LockAndFinalPromotionHaveOneOrder()
    {
        using var session = new AuthenticationSession(new Gateway());
        await session.SignInAsync("fixture", "fixture");
        var lease = session.Capture(Permission.ExportVisitorGuide);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var order = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var commit = Task.Run(() => session.Commit(lease, Permission.ExportVisitorGuide, lease.User, () =>
        {
            entered.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            order.Enqueue("committed"); return true;
        }));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var locking = Task.Run(() => { session.Lock(); order.Enqueue("locked"); });
        release.Set();
        await Task.WhenAll(commit, locking);
        Assert.Equal(new[] { "committed", "locked" }, order.ToArray());
        Assert.True(lease.CancellationToken.IsCancellationRequested);
    }

    [Fact, Trait("Acceptance", "T-AUTH-05")]
    public async Task DisposalCancelsWorkAndCannotBeReopenedByPendingAuthentication()
    {
        var pending = new TaskCompletionSource<UserAccess?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new AuthenticationSession(new Gateway(pending.Task));
        var login = session.SignInAsync("fixture", "fixture").AsTask();
        session.Dispose(); pending.SetResult(Gateway.Access());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => login);
        Assert.Throws<ObjectDisposedException>(() => session.Capture(Permission.Read));
        session.Dispose();
    }

    [Fact, Trait("Acceptance", "T-AUTH-04")]
    public async Task IdleNotificationFailuresDoNotEscapeOrPreventOtherLockObservers()
    {
        var clock = new FakeTimeProvider();
        using var session = new AuthenticationSession(new Gateway(), clock, TimeSpan.FromMinutes(1));
        await session.SignInAsync("fixture", "fixture");
        var lease = session.Capture(Permission.Read);
        using var callback = lease.CancellationToken.Register(() => throw new InvalidOperationException("private fixture callback text"));
        session.Changed += (_, _) => throw new InvalidOperationException("private fixture observer text");
        var observedLock = false;
        session.Changed += (_, _) => observedLock = session.Current is null;
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(observedLock);
        Assert.True(lease.CancellationToken.IsCancellationRequested);
        Assert.Null(session.Current);
        Assert.Equal(2, session.NotificationFailureCount);
    }

    [Fact]
    public async Task AutomaticSignInOpensALockableSessionAndRejectsAMissingAdministrator()
    {
        var administrator = Gateway.Access() with { Role = UserRole.Administrator };
        using var session = new AuthenticationSession(new Gateway(access: administrator));
        Assert.Equal(administrator, await session.SignInAutomaticallyAsync());
        Assert.Equal("ALREADY_AUTHENTICATED", (await Assert.ThrowsAsync<UseCaseException>(() => session.SignInAutomaticallyAsync().AsTask())).Code);
        var lease = session.Capture(Permission.BackupOrRestore);
        session.Lock();
        Assert.Null(session.Current);
        Assert.True(lease.CancellationToken.IsCancellationRequested);

        using var unavailable = new AuthenticationSession(new Gateway(automatic: false));
        Assert.Equal("AUTH_FAILED", (await Assert.ThrowsAsync<UseCaseException>(() => unavailable.SignInAutomaticallyAsync().AsTask())).Code);
        Assert.Null(unavailable.Current);
    }

    private sealed class Gateway(Task<UserAccess?>? pending = null, UserAccess? access = null, bool automatic = true) : IAuthenticationGateway
    {
        private readonly UserAccess authenticated = access ?? Access();
        public ValueTask<UserAccess?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken) => pending is null ? new(authenticated) : new(pending);
        public ValueTask<UserAccess?> AuthenticateAutomaticallyAsync(CancellationToken cancellationToken) => new(automatic ? authenticated : null);
        public static UserAccess Access() => new(Guid.NewGuid(), "架空入力者", UserRole.Editor, UserStatus.Active, 1);
    }
}
