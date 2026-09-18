using CommunityToolkit.Mvvm.ComponentModel;

namespace Zen.Mvvm.Comparison;

public sealed partial class ToolkitHolder : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    [ObservableProperty] public partial int Value { get; set; }
}
