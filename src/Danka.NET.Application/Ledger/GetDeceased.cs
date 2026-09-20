using Zendiator;
namespace Danka.NET.Application.Ledger;
public sealed record GetDeceased(Guid Id) : IQuery<DeceasedDetails?>;
