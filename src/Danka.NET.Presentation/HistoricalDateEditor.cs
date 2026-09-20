using Danka.NET.Domain.Dates;
using Zen.Mvvm;

namespace Danka.NET.Presentation;

/// <summary>Editable historical-date fields without inventing a Gregorian conversion.</summary>
[ViewModel]
public sealed partial class HistoricalDateEditor : ObservableObject
{
    private static readonly System.ComponentModel.PropertyChangedEventArgs ConfirmedAtChanged = new(nameof(ConfirmedAt));
    private static readonly System.ComponentModel.PropertyChangedEventArgs ConfirmedByChanged = new(nameof(ConfirmedBy));
    private HistoricalDate? original;

    public HistoricalDateEditor() => Load(null);

    [Observable] public partial bool IsPresent { get; set; }
    [Observable] public partial string RawText { get; set; }
    [Observable] public partial CalendarKind SourceCalendar { get; set; }
    [Observable] public partial DatePrecision Precision { get; set; }
    [Observable] public partial GregorianBasis GregorianBasis { get; set; }
    [Observable] public partial VerificationStatus VerificationStatus { get; set; }
    [Observable] public partial string YearText { get; set; }
    [Observable] public partial string MonthText { get; set; }
    [Observable] public partial string DayText { get; set; }
    [Observable] public partial string BasisNote { get; set; }

    public string ConfirmedBy => original?.VerifiedByUserId is { } id ? id.ToString() : string.Empty;
    public string ConfirmedAt => original?.VerifiedAtUtc?.ToLocalTime().ToString("yyyy/MM/dd HH:mm") ?? string.Empty;

    public void Load(HistoricalDate? value)
    {
        original = value;
        IsPresent = value is not null;
        RawText = value?.RawText ?? string.Empty;
        SourceCalendar = value?.SourceCalendar ?? CalendarKind.Unknown;
        Precision = value?.Precision ?? DatePrecision.Unknown;
        GregorianBasis = value?.GregorianBasis ?? GregorianBasis.None;
        VerificationStatus = value?.VerificationStatus ?? VerificationStatus.Unverified;
        YearText = value?.GregorianYear?.ToString() ?? string.Empty;
        MonthText = value?.Month?.ToString() ?? string.Empty;
        DayText = value?.Day?.ToString() ?? string.Empty;
        BasisNote = value?.BasisNoteRaw ?? string.Empty;
        OnPropertyChanged(ConfirmedByChanged);
        OnPropertyChanged(ConfirmedAtChanged);
    }

    public HistoricalDate? Build()
    {
        if (!IsPresent) return null;
        var value = new HistoricalDate
        {
            RawText = NullIfEmpty(RawText), SourceCalendar = SourceCalendar, Precision = Precision,
            GregorianBasis = GregorianBasis, VerificationStatus = VerificationStatus,
            GregorianYear = Number(YearText), Month = Number(MonthText), Day = Number(DayText),
            BasisNoteRaw = NullIfEmpty(BasisNote),
            VerifiedByUserId = original?.VerifiedByUserId, VerifiedAtUtc = original?.VerifiedAtUtc
        };
        return value == original ? original : value;
    }

    public bool HasChanges => Build() != original;

    private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;
    private static int? Number(string value) => string.IsNullOrWhiteSpace(value) ? null : int.TryParse(value, out var number) ? number : 0;
}
