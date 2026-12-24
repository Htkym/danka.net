using Zendiator;
using Danka.NET.Application.Ledger;

namespace Danka.NET.Application.Memorial;

[Handler]
public sealed class SetMemorialRuleStatusHandler(MemorialService service) : ICommandHandler<SetMemorialRuleStatus, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(SetMemorialRuleStatus request, CancellationToken cancellationToken) => service.SetStatusAsync(request, cancellationToken);
}
