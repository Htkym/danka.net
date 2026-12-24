using Zendiator;

namespace Danka.NET.Application.Security;

[Handler]
public sealed class GetAuditEventsHandler(AdminSecurityService service) : IQueryHandler<GetAuditEvents, IReadOnlyList<AuditEventDetails>>
{
    public ValueTask<IReadOnlyList<AuditEventDetails>> HandleAsync(GetAuditEvents request, CancellationToken cancellationToken) =>
        service.GetAuditEventsAsync(request, cancellationToken);
}
