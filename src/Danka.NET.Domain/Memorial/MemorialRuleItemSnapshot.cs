namespace Danka.NET.Domain.Memorial;

public sealed record MemorialRuleItemSnapshot(Guid Id, string ItemCode, string Label, int YearOffset, int SortOrder, bool IsEnabled);
