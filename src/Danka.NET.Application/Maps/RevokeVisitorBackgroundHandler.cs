using Danka.NET.Application.Ledger;
using Zendiator;

namespace Danka.NET.Application.Maps;

[Handler]
public sealed class RevokeVisitorBackgroundHandler(MapService service) : ICommandHandler<RevokeVisitorBackground, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(RevokeVisitorBackground request, CancellationToken cancellationToken) => service.RevokeVisitorBackgroundAsync(request, cancellationToken);
}
