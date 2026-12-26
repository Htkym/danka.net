using Zendiator;
namespace Danka.NET.Application.Burial;
[Handler]
public sealed class GetBurialSpaceHandler(BurialService service) : IQueryHandler<GetBurialSpace, BurialSpaceDetails?>
{
    public ValueTask<BurialSpaceDetails?> HandleAsync(GetBurialSpace request, CancellationToken cancellationToken) => service.GetAsync(request.Id, cancellationToken, request.Deleted);
}
