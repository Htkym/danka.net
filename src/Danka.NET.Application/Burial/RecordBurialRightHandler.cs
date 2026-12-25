using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class RecordBurialRightHandler(BurialService service) : ICommandHandler<RecordBurialRight, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(RecordBurialRight request, CancellationToken cancellationToken) => service.RecordRightAsync(request, cancellationToken);
}
