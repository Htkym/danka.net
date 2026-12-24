using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class VoidIntermentHandler(BurialService service) : ICommandHandler<VoidInterment, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(VoidInterment request, CancellationToken cancellationToken) => service.VoidIntermentAsync(request, cancellationToken);
}
