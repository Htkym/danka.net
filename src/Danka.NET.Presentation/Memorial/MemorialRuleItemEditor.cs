using Danka.NET.Domain.Memorial;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Memorial;

[ViewModel]
public sealed partial class MemorialRuleItemEditor : ObservableObject
{
    public MemorialRuleItemEditor(Guid id, string itemCode, string label, int yearOffset, int sortOrder, bool isEnabled)
    {
        Id = id;
        ItemCode = itemCode;
        Label = label;
        YearOffset = yearOffset;
        SortOrder = sortOrder;
        IsEnabled = isEnabled;
    }

    public Guid Id { get; }
    [Observable] public partial string ItemCode { get; set; }
    [Observable] public partial string Label { get; set; }
    [Observable] public partial int YearOffset { get; set; }
    [Observable] public partial int SortOrder { get; set; }
    [Observable] public partial bool IsEnabled { get; set; }

    public MemorialRuleItemSnapshot ToSnapshot() => new(Id, ItemCode, Label, YearOffset, SortOrder, IsEnabled);
}
