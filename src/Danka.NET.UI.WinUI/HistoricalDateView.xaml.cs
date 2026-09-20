using Danka.NET.Domain.Dates;
using Danka.NET.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class HistoricalDateView : UserControl
{
    public HistoricalDateEditor ViewModel => (HistoricalDateEditor)DataContext;
    public Array CalendarKinds { get; } = Enum.GetValues<CalendarKind>();
    public Array Precisions { get; } = Enum.GetValues<DatePrecision>();
    public Array GregorianBases { get; } = Enum.GetValues<GregorianBasis>();
    public Array VerificationStatuses { get; } = Enum.GetValues<VerificationStatus>();

    public HistoricalDateView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    public static Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility TextVisibility(string value) => BoolToVisibility(!string.IsNullOrEmpty(value));
}
