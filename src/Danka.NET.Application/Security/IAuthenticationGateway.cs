namespace Danka.NET.Application.Security;

/// <summary>Infrastructure verifies credentials and persists failure controls before returning access.</summary>
public interface IAuthenticationGateway
{
    ValueTask<UserAccess?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken);
    ValueTask<UserAccess?> AuthenticateAutomaticallyAsync(CancellationToken cancellationToken);
}
