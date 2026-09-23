using Zendiator;

namespace Danka.NET.Application.Security;

public sealed class SaveAppUserHandler(AdminSecurityService service) : ICommandHandler<SaveAppUser, AppUserDetails>
{
    public ValueTask<AppUserDetails> HandleAsync(SaveAppUser request, CancellationToken cancellationToken) =>
        service.SaveUserAsync(request, cancellationToken);
}
