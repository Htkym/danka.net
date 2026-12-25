using Zendiator;

namespace Danka.NET.Application.Ledger;

[Handler]
public sealed class GetPeopleHandler(PersonService service) : IQueryHandler<GetPeople, IReadOnlyList<PersonDetails>>
{
    public ValueTask<IReadOnlyList<PersonDetails>> HandleAsync(GetPeople request, CancellationToken cancellationToken) =>
        service.SearchAsync(request.Search, request.HouseholdId, request.Deleted, request.Skip, request.Take, cancellationToken);
}
