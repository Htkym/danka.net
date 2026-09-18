namespace Danka.NET.Domain.Records;

public sealed class MemorialRuleItem : Entity
{
    public Guid RuleSetId { get; set; }
    public string ItemCode { get; set; } = "";
    public string Label { get; set; } = "";
    public int YearOffset { get; set; }
    public int SortOrder { get; set; }
    public bool IsEnabled { get; set; } = true;
}
