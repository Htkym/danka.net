using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed class SetDeceasedDeletedHandler(DeceasedService service) : ICommandHandler<SetDeceasedDeleted, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SetDeceasedDeleted request, CancellationToken cancellationToken) => service.SetDeletedAsync(request, cancellationToken);
}
