using Zendiator;

namespace Danka.NET.Application.Ledger;

[Handler]
public sealed class SaveDeceasedHandler(DeceasedService service) : ICommandHandler<SaveDeceased, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SaveDeceased request, CancellationToken cancellationToken) => service.SaveAsync(request, cancellationToken);
}
