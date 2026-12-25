using Zendiator;

namespace Danka.NET.Application.Security;

[Handler]
public sealed class SignInHandler(IAuthenticationSession session) : ICommandHandler<SignIn, UserAccess>
{
    public ValueTask<UserAccess> HandleAsync(SignIn request, CancellationToken cancellationToken) => session.SignInAsync(request.LoginName, request.Password, cancellationToken);
}
