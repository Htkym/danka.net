using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class SetBurialSpaceDeletedHandler(BurialService service) : ICommandHandler<SetBurialSpaceDeleted, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SetBurialSpaceDeleted request, CancellationToken cancellationToken) => service.SetDeletedAsync(request, cancellationToken);
}
