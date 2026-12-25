using Zendiator;

namespace Danka.NET.Application.Ledger;

[Handler]
public sealed class SetPersonDeletedHandler(PersonService service) : ICommandHandler<SetPersonDeleted, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SetPersonDeleted request, CancellationToken cancellationToken) => service.SetDeletedAsync(request, cancellationToken);
}
