using System.ComponentModel;
using Danka.NET.Domain.Maps;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Maps;

[ViewModel]
public sealed partial class MapShapeEditor : ObservableObject
{
    private static readonly PropertyChangedEventArgs XChanged = new(nameof(X));
    private static readonly PropertyChangedEventArgs YChanged = new(nameof(Y));
    private static readonly PropertyChangedEventArgs WidthChanged = new(nameof(Width));
    private static readonly PropertyChangedEventArgs HeightChanged = new(nameof(Height));
    private static readonly PropertyChangedEventArgs LabelChanged = new(nameof(Label));

    public MapShapeEditor(MapShapeDraft value, string? spaceName = null)
    {
        Value = value;
        this.spaceName = spaceName;
    }

    private string? spaceName;
    [Observable] public partial MapShapeDraft Value { get; private set; }
    [Observable] public partial bool IsSelected { get; private set; }
    public double X => Value.Bounds.X;
    public double Y => Value.Bounds.Y;
    public double Width => Value.Bounds.Width;
    public double Height => Value.Bounds.Height;
    public string Label => Value.BurialSpaceId is null ? "未紐付け" : spaceName ?? $"区画 {Value.BurialSpaceId}";

    public void Load(MapShapeDraft value, string? nextSpaceName = null)
    {
        Value = value;
        spaceName = nextSpaceName;
        OnPropertyChanged(XChanged); OnPropertyChanged(YChanged); OnPropertyChanged(WidthChanged); OnPropertyChanged(HeightChanged); OnPropertyChanged(LabelChanged);
    }

    public void SetSpaceLabel(string? value)
    {
        spaceName = value;
        OnPropertyChanged(LabelChanged);
    }

    internal void SetSelected(bool value) => IsSelected = value;
}
