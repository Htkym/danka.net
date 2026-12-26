using System.Collections.ObjectModel;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Memorial;

public static class MemorialCalculator
{
    public static MemorialCandidateBatch Calculate(int targetYear, MemorialRuleSnapshot rule, IEnumerable<MemorialInput> input, long inputContentSequence, DateTimeOffset generatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(input);
        // Freeze the selected rule before caller-controlled input enumeration can mutate it.
        rule = rule with { Items = rule.Items is null ? null! : Snapshot(rule.Items) };
        var ruleIssues = rule.Validate();
        if (ruleIssues.Count != 0) throw new DomainValidationException(ruleIssues);
        if (targetYear is < 1 or > 9999) throw DomainValidation.Exception("TARGET_YEAR_INVALID", nameof(targetYear), "The target year must be between 1 and 9999.");
        if (inputContentSequence < 0) throw DomainValidation.Exception("INPUT_CONTENT_SEQUENCE_INVALID", nameof(inputContentSequence), "The input content sequence cannot be negative.");
        if (rule.Status != RuleSetStatus.Confirmed) throw DomainValidation.Exception("RULE_NOT_CONFIRMED", nameof(rule.Status), "Only confirmed rules can calculate candidates.");
        if (targetYear < rule.EffectiveFromTargetYear || (rule.EffectiveToTargetYear.HasValue && targetYear > rule.EffectiveToTargetYear.Value))
            throw DomainValidation.Exception("TARGET_YEAR_OUTSIDE_RULE", nameof(targetYear), "The target year is outside the rule range.");

        var inputs = input.ToList();
        var seenRecords = new HashSet<Guid>();
        if (inputs.Any(item => item is null || !seenRecords.Add(item.DeceasedRecordId)))
            throw DomainValidation.Exception("DECEASED_RECORD_DUPLICATE", nameof(input), "Each deceased record may occur only once.");

        var enabled = rule.Items.Where(candidate => candidate.IsEnabled).OrderBy(candidate => candidate.SortOrder)
            .ThenBy(candidate => candidate.ItemCode, StringComparer.Ordinal).ToArray();
        var candidates = new List<MemorialCandidate>();
        var unresolved = new List<UnresolvedMemorial>();
        foreach (var item in inputs)
        {
            var date = item.DeathDate;
            var deathYear = default(int);
            string? reason = "DeathDateInvalid";
            if (date is null || !TryGetDeathYear(date, out deathYear, out reason))
            {
                unresolved.Add(new(item.DeceasedRecordId, Snapshot([reason ?? "DeathDateInvalid"])));
                continue;
            }

            var households = Snapshot((item.Households ?? []).Where(h => h is not null).GroupBy(h => h.Id).OrderBy(group => group.Key).Select(group => group.First()));
            var calculatedYearOutOfRange = false;
            foreach (var ruleItem in enabled)
            {
                var calculatedYear = deathYear + ruleItem.YearOffset;
                if (calculatedYear is < 1 or > 9999)
                {
                    calculatedYearOutOfRange = true;
                    continue;
                }
                if (calculatedYear != targetYear) continue;
                var reasons = new List<string>();
                var theoreticalDate = ResolveDate(date, targetYear, rule.LeapDayPolicy, reasons, out var resolution);
                if (date.VerificationStatus != VerificationStatus.Confirmed) reasons.Add("DeathDateNotConfirmed");
                candidates.Add(new(item.DeceasedRecordId, ruleItem.Id, item.SecularName, item.DharmaName, households, ruleItem.Label, deathYear, ruleItem.YearOffset, theoreticalDate, resolution, Snapshot(reasons)));
            }
            if (calculatedYearOutOfRange)
                unresolved.Add(new(item.DeceasedRecordId, Snapshot(["CalculatedTargetYearOutOfRange"])));
        }

        return new(targetYear, rule.Id, rule.Version, inputContentSequence, generatedAtUtc, Snapshot(candidates), Snapshot(unresolved));
    }

    private static bool TryGetDeathYear(HistoricalDate date, out int year, out string? reason)
    {
        year = default;
        reason = null;
        if (date.Validate().Count != 0) { reason = "DeathDateInvalid"; return false; }
        if (date.Precision == DatePrecision.Unknown || !date.GregorianYear.HasValue) { reason = "DeathYearUnknown"; return false; }
        year = date.GregorianYear.Value;
        return true;
    }

    private static DateOnly? ResolveDate(HistoricalDate date, int targetYear, LeapDayPolicy policy, List<string> reasons, out DateResolution resolution)
    {
        if (date.Precision == DatePrecision.Year) { reasons.Add("DeathDateYearOnly"); resolution = DateResolution.YearOnly; return null; }
        if (date.Precision == DatePrecision.YearMonth) { reasons.Add("DeathDateYearMonthOnly"); resolution = DateResolution.YearMonthOnly; return null; }

        var source = date.GetDateOrNull();
        if (source is null) { resolution = DateResolution.YearOnly; return null; }
        if (source.Value.Month == 2 && source.Value.Day == 29 && !DateTime.IsLeapYear(targetYear))
        {
            reasons.Add("LeapDayAdjustmentRequired");
            if (policy == LeapDayPolicy.February28) { resolution = DateResolution.Exact; return new(targetYear, 2, 28); }
            if (policy == LeapDayPolicy.March01) { resolution = DateResolution.Exact; return new(targetYear, 3, 1); }
            resolution = DateResolution.LeapDayNeedsReview;
            return null;
        }
        resolution = DateResolution.Exact;
        return new(targetYear, source.Value.Month, source.Value.Day);
    }

    private static IReadOnlyList<T> Snapshot<T>(IEnumerable<T> source) => new ReadOnlyCollection<T>(source.ToList());
}
