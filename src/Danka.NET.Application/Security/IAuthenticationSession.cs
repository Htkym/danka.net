namespace Danka.NET.Application.Security;

public interface IAuthenticationSession
{
    UserAccess? Current { get; }
    event EventHandler? Changed;
    ValueTask<UserAccess> SignInAsync(string loginName, string password, CancellationToken cancellationToken = default);
    SessionLease Capture(Permission permission);
    void EnsureCurrent(SessionLease lease);
    T Commit<T>(SessionLease lease, Permission permission, UserAccess? latestUser, Func<T> commit);
    void RecordActivity();
    void Lock();
}
