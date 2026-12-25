using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class RecordIntermentHandler(BurialService service) : ICommandHandler<RecordInterment, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(RecordInterment request, CancellationToken cancellationToken) => service.RecordIntermentAsync(request, cancellationToken);
}
