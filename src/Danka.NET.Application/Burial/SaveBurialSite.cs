using Zendiator;
using Danka.NET.Application.Ledger;
namespace Danka.NET.Application.Burial;
public sealed record SaveBurialSite(Guid OperationId, Guid SiteId, long ExpectedRevision, BurialSiteInput Input, string? Reason = null) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(SaveBurialSite);
}
