using Zendiator;
namespace Danka.NET.Application.Ledger;
[Handler]
public sealed class GetDeceasedHandler(DeceasedService service) : IQueryHandler<GetDeceased, DeceasedDetails?>
{
    public ValueTask<DeceasedDetails?> HandleAsync(GetDeceased request, CancellationToken cancellationToken) => service.GetAsync(request.Id, cancellationToken, request.Deleted);
}
