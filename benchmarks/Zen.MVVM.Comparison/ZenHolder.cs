namespace Zen.Mvvm.Comparison;

[ViewModel]
public sealed partial class ZenHolder
{
    [Observable] public partial int Value { get; set; }
}
