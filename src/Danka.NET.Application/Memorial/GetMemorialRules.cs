using Zendiator;

namespace Danka.NET.Application.Memorial;

public sealed record GetMemorialRules : IQuery<IReadOnlyList<MemorialRuleDetails>>
{
    public override string ToString() => nameof(GetMemorialRules);
}
