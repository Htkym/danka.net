using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Memorial;

public interface IMemorialRepository
{
    ValueTask<DayScheduleRule?> LatestDayRuleAsync(CancellationToken token);
    void Add(DayScheduleRule rule);
    ValueTask<MemorialRuleSet?> FindAsync(Guid id, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<MemorialRuleSet>> ListAsync(CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<MemorialRuleItem>> ItemsAsync(Guid ruleSetId, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<MemorialInput>> ReadInputsAsync(int targetYear, IReadOnlyList<MemorialRuleItem> items, CancellationToken cancellationToken);
    ValueTask<IReadOnlyDictionary<Guid, MemorialAddress>> ReadAddressesAsync(IReadOnlyCollection<Guid> householdIds, CancellationToken cancellationToken);
    ValueTask<IReadOnlyDictionary<Guid, RegisterEntry>> ReadRegisterAsync(IReadOnlyCollection<Guid> ids, CancellationToken token);
    void Add(MemorialRuleSet value);
    void Add(MemorialRuleItem value);
    void Remove(MemorialRuleItem value);
    void Update(MemorialRuleSet value);
}
