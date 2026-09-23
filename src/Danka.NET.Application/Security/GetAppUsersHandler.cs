using Zendiator;

namespace Danka.NET.Application.Security;

public sealed class GetAppUsersHandler(AdminSecurityService service) : IQueryHandler<GetAppUsers, IReadOnlyList<AppUserDetails>>
{
    public ValueTask<IReadOnlyList<AppUserDetails>> HandleAsync(GetAppUsers request, CancellationToken cancellationToken) =>
        service.GetUsersAsync(cancellationToken);
}
