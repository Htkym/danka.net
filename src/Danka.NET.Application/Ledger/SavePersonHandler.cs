using Zendiator;

namespace Danka.NET.Application.Ledger;

[Handler]
public sealed class SavePersonHandler(PersonService service) : ICommandHandler<SavePerson, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SavePerson request, CancellationToken cancellationToken) => service.SaveAsync(request, cancellationToken);
}
