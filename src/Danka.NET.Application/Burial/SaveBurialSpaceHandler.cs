using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class SaveBurialSpaceHandler(BurialService service) : ICommandHandler<SaveBurialSpace, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SaveBurialSpace request, CancellationToken cancellationToken) => service.SaveSpaceAsync(request, cancellationToken);
}
