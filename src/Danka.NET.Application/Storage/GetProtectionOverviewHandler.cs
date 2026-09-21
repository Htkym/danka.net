using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed class GetProtectionOverviewHandler(WorkspaceProtectionService service) : IQueryHandler<GetProtectionOverview, ProtectionOverview>
{
    public ValueTask<ProtectionOverview> HandleAsync(GetProtectionOverview request, CancellationToken cancellationToken) => service.GetOverviewAsync(cancellationToken);
}
