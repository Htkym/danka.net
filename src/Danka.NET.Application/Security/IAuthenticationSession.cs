namespace Danka.NET.Application.Security;

public interface IAuthenticationSession
{
    UserAccess? Current { get; }
    TimeSpan? TimeUntilLock { get; }
    event EventHandler? Changed;
    ValueTask<UserAccess> SignInAsync(string loginName, string password, CancellationToken cancellationToken = default);
    ValueTask<UserAccess> SignInAutomaticallyAsync(CancellationToken cancellationToken = default);
    SessionLease Capture(Permission permission);
    void EnsureCurrent(SessionLease lease);
    void RecordActivity();
    void Lock();
}
