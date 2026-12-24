using Danka.NET.Domain.Memorial;
using Zendiator;

namespace Danka.NET.Application.Memorial;

[Handler]
public sealed class CalculateMemorialCandidatesHandler(MemorialService service) : IQueryHandler<CalculateMemorialCandidates, MemorialCandidateBatch>
{
    public ValueTask<MemorialCandidateBatch> HandleAsync(CalculateMemorialCandidates request, CancellationToken cancellationToken) =>
        service.CalculateAsync(request.TargetYear, request.RuleSetId, cancellationToken);
}
