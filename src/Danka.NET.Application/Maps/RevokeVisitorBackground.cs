using Danka.NET.Application.Ledger;
using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record RevokeVisitorBackground(Guid OperationId, Guid ApprovalId, long ExpectedRevision, string Reason) : ICommand<LedgerSaveResult>;
