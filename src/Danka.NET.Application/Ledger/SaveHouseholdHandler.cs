using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed class SaveHouseholdHandler(HouseholdService households) : ICommandHandler<SaveHousehold, HouseholdSaveResult>
{
    public ValueTask<HouseholdSaveResult> HandleAsync(SaveHousehold request, CancellationToken cancellationToken) => households.SaveAsync(request, cancellationToken);
}
