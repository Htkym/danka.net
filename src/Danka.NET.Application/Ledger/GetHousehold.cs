using Zendiator;
namespace Danka.NET.Application.Ledger;
public sealed record GetHousehold(Guid Id, bool Deleted = false) : IQuery<HouseholdDetails?>;
