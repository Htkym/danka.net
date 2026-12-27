using Zendiator;
namespace Danka.NET.Application.Ledger;
[Handler]
public sealed class GetPersonHandler(PersonService service) : IQueryHandler<GetPerson, PersonDetails?>
{
    public ValueTask<PersonDetails?> HandleAsync(GetPerson request, CancellationToken cancellationToken) => service.GetAsync(request.Id, cancellationToken, request.Deleted);
}
