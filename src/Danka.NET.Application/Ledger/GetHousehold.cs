using Zendiator;
namespace Danka.NET.Application.Ledger;
public sealed record GetHousehold(Guid Id) : IQuery<HouseholdDetails?>;
