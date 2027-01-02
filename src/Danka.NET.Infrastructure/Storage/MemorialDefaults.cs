using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal static class MemorialDefaults
{
    internal static void Seed(DankaDbContext db, Guid administratorId, DateTimeOffset now)
    {
        if (!db.Set<MemorialRuleSet>().Any(rule => rule.Status == RuleSetStatus.Confirmed))
        {
            var id = Guid.NewGuid();
            db.Add(new MemorialRuleSet
            {
                Id = id, RuleSetCode = id.ToString("N"), Version = 1, NameRaw = "標準",
                EffectiveFromTargetYear = 1, EffectiveToTargetYear = 9999, Status = RuleSetStatus.Confirmed,
                ConfirmedByUserId = administratorId, ConfirmedAtUtc = now
            });
            foreach (var number in MemorialYearMath.Standard)
                db.Add(MemorialYearMath.CreateItem(id, number));
        }
        if (!db.Set<DayScheduleRule>().Any())
            db.Add(new DayScheduleRule
            {
                Id = Guid.NewGuid(), Version = 1, ConfirmedByUserId = administratorId, ConfirmedAtUtc = now,
                IncludeDeathDay = true, ObonMonth = 8, ObonDay = 13, ObonAfterFortyNine = true
            });
    }
}
