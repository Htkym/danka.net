using Danka.NET.Domain.Memorial;
using Zendiator;

namespace Danka.NET.Application.Memorial;

public sealed record CalculateMemorialCandidates(int TargetYear, Guid RuleSetId) : IQuery<MemorialCandidateBatch>
{
    public override string ToString() => nameof(CalculateMemorialCandidates);
}
