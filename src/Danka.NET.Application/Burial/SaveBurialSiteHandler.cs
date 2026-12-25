using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class SaveBurialSiteHandler(BurialService service) : ICommandHandler<SaveBurialSite, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SaveBurialSite request, CancellationToken cancellationToken) => service.SaveSiteAsync(request, cancellationToken);
}
