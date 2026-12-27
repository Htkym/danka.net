using Zendiator;
namespace Danka.NET.Application.Ledger;
public sealed record GetDeceased(Guid Id, bool Deleted = false) : IQuery<DeceasedDetails?>;
