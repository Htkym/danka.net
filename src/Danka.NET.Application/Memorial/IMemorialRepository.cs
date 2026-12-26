using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Memorial;

public interface IMemorialRepository
{
    ValueTask<MemorialRuleSet?> FindAsync(Guid id, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<MemorialRuleSet>> ListAsync(CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<MemorialRuleItem>> ItemsAsync(Guid ruleSetId, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<MemorialInput>> ReadInputsAsync(CancellationToken cancellationToken);
    ValueTask<IReadOnlyDictionary<Guid, MemorialAddress>> ReadAddressesAsync(IReadOnlyCollection<Guid> householdIds, CancellationToken cancellationToken);
    void Add(MemorialRuleSet value);
    void Add(MemorialRuleItem value);
    void Remove(MemorialRuleItem value);
    void Update(MemorialRuleSet value);
}
