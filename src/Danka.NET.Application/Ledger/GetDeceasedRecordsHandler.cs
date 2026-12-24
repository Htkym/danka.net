using Zendiator;

namespace Danka.NET.Application.Ledger;

[Handler]
public sealed class GetDeceasedRecordsHandler(DeceasedService service) : IQueryHandler<GetDeceasedRecords, IReadOnlyList<DeceasedDetails>>
{
    public ValueTask<IReadOnlyList<DeceasedDetails>> HandleAsync(GetDeceasedRecords request, CancellationToken cancellationToken) =>
        service.SearchAsync(request.Search, request.HouseholdId, request.Deleted, request.Skip, request.Take, cancellationToken);
}
