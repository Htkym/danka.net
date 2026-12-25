using Zendiator;

namespace Danka.NET.Application.Security;

[Handler]
public sealed class GetAppUsersHandler(AdminSecurityService service) : IQueryHandler<GetAppUsers, IReadOnlyList<AppUserDetails>>
{
    public ValueTask<IReadOnlyList<AppUserDetails>> HandleAsync(GetAppUsers request, CancellationToken cancellationToken) =>
        service.GetUsersAsync(cancellationToken);
}
