using Zendiator;
namespace Danka.NET.Application.Ledger;
public sealed class GetHouseholdHandler(HouseholdService service) : IQueryHandler<GetHousehold, HouseholdDetails?>
{
    public ValueTask<HouseholdDetails?> HandleAsync(GetHousehold request, CancellationToken cancellationToken) => service.GetAsync(request.Id, cancellationToken);
}
