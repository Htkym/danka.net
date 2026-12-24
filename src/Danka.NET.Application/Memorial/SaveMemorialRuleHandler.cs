using Zendiator;
using Danka.NET.Application.Ledger;

namespace Danka.NET.Application.Memorial;

[Handler]
public sealed class SaveMemorialRuleHandler(MemorialService service) : ICommandHandler<SaveMemorialRule, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SaveMemorialRule request, CancellationToken cancellationToken) => service.SaveAsync(request, cancellationToken);
}
