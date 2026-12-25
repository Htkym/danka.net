using Zendiator;

namespace Danka.NET.Application.Ledger;

[Handler]
public sealed class SetHouseholdDeletedHandler(HouseholdService households) : ICommandHandler<SetHouseholdDeleted, HouseholdSaveResult>
{
    public ValueTask<HouseholdSaveResult> HandleAsync(SetHouseholdDeleted request, CancellationToken cancellationToken) => households.SetDeletedAsync(request, cancellationToken);
}
