using Zendiator;

namespace Danka.NET.Application.Security;

[Handler]
public sealed class SignInAutomaticallyHandler(IAuthenticationSession session) : ICommandHandler<SignInAutomatically, UserAccess>
{
    public ValueTask<UserAccess> HandleAsync(SignInAutomatically request, CancellationToken cancellationToken) => session.SignInAutomaticallyAsync(cancellationToken);
}
