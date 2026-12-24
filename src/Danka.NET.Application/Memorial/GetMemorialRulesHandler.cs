using Zendiator;

namespace Danka.NET.Application.Memorial;

[Handler]
public sealed class GetMemorialRulesHandler(MemorialService service) : IQueryHandler<GetMemorialRules, IReadOnlyList<MemorialRuleDetails>>
{
    public ValueTask<IReadOnlyList<MemorialRuleDetails>> HandleAsync(GetMemorialRules request, CancellationToken cancellationToken) => service.ListAsync(cancellationToken);
}
