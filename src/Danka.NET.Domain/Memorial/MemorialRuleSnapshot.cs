using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Memorial;

public sealed record MemorialRuleSnapshot(
    Guid Id,
    int Version,
    int EffectiveFromTargetYear,
    int? EffectiveToTargetYear,
    RuleSetStatus Status,
    LeapDayPolicy LeapDayPolicy,
    Guid? ConfirmedByUserId,
    DateTimeOffset? ConfirmedAtUtc,
    IReadOnlyList<MemorialRuleItemSnapshot> Items)
{
    public IReadOnlyList<DomainIssue> Validate()
    {
        var issues = new List<DomainIssue>();
        if (Id == Guid.Empty) Add("RULE_ID_REQUIRED", nameof(Id), "The rule set ID is required.");
        if (Version < 1) Add("RULE_VERSION_INVALID", nameof(Version), "The rule version must be positive.");
        if (EffectiveFromTargetYear is < 1 or > 9999) Add("RULE_EFFECTIVE_FROM_INVALID", nameof(EffectiveFromTargetYear), "The effective year must be between 1 and 9999.");
        if (EffectiveToTargetYear is < 1 or > 9999 || EffectiveToTargetYear < EffectiveFromTargetYear)
            Add("RULE_EFFECTIVE_RANGE_INVALID", nameof(EffectiveToTargetYear), "The effective year range is invalid.");
        if (!DomainValidation.IsKnown(Status)) Add("RULE_STATUS_INVALID", nameof(Status), "The rule status is invalid.");
        if (!DomainValidation.IsKnown(LeapDayPolicy)) Add("RULE_LEAP_POLICY_INVALID", nameof(LeapDayPolicy), "The leap day policy is invalid.");
        if (Status == RuleSetStatus.Confirmed && (ConfirmedByUserId is not { } confirmedBy || confirmedBy == Guid.Empty || ConfirmedAtUtc is null))
            Add("RULE_CONFIRMATION_REQUIRED", nameof(Status), "Confirmed rules require a confirmer and time.");
        if (Status != RuleSetStatus.Confirmed && (ConfirmedByUserId.HasValue || ConfirmedAtUtc.HasValue))
            Add("RULE_CONFIRMATION_UNEXPECTED", nameof(Status), "Only confirmed rules may contain confirmation details.");

        if (Items is null) Add("RULE_ITEMS_REQUIRED", nameof(Items), "Rule items are required.");
        else
        {
            var ids = new HashSet<Guid>();
            var codes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in Items)
            {
                if (item is null) { Add("RULE_ITEM_INVALID", nameof(Items), "A rule item is invalid."); continue; }
                if (item.Id == Guid.Empty || !ids.Add(item.Id)) Add("RULE_ITEM_ID_DUPLICATE", nameof(Items), "Rule item IDs must be unique.");
                if (string.IsNullOrWhiteSpace(item.ItemCode) || !codes.Add(item.ItemCode)) Add("RULE_ITEM_CODE_DUPLICATE", nameof(Items), "Rule item codes must be unique and nonempty.");
                if (item.YearOffset is < 1 or > 9998) Add("RULE_ITEM_OFFSET_INVALID", nameof(Items), "Rule item offsets must be between 1 and 9998.");
            }
        }
        return issues;

        void Add(string code, string field, string message) => issues.Add(new DomainIssue(code, field, message));
    }
}
