using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class SaveLocationHandler(BurialService service) : ICommandHandler<SaveLocation, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SaveLocation request, CancellationToken cancellationToken) => service.SaveLocationAsync(request, cancellationToken);
}
