using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class VoidBurialRightHandler(BurialService service) : ICommandHandler<VoidBurialRight, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(VoidBurialRight request, CancellationToken cancellationToken) => service.VoidRightAsync(request, cancellationToken);
}
