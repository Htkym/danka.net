using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Dates;

public sealed record HistoricalDate
{
    public string? RawText { get; init; }
    public CalendarKind SourceCalendar { get; init; } = CalendarKind.Unknown;
    public int? GregorianYear { get; init; }
    public int? Month { get; init; }
    public int? Day { get; init; }
    public DatePrecision Precision { get; init; } = DatePrecision.Unknown;
    public GregorianBasis GregorianBasis { get; init; } = GregorianBasis.None;
    public VerificationStatus VerificationStatus { get; init; } = VerificationStatus.Unverified;
    public Guid? VerifiedByUserId { get; init; }
    public DateTimeOffset? VerifiedAtUtc { get; init; }
    public string? BasisNoteRaw { get; init; }

    public IReadOnlyList<DomainIssue> Validate()
    {
        var issues = new List<DomainIssue>();
        if (!DomainValidation.IsKnown(SourceCalendar)) Add("DATE_CALENDAR_INVALID", nameof(SourceCalendar), "The calendar kind is invalid.");
        if (!DomainValidation.IsKnown(Precision)) Add("DATE_PRECISION_INVALID", nameof(Precision), "The date precision is invalid.");
        if (!DomainValidation.IsKnown(GregorianBasis)) Add("DATE_BASIS_INVALID", nameof(GregorianBasis), "The Gregorian basis is invalid.");
        if (!DomainValidation.IsKnown(VerificationStatus)) Add("DATE_VERIFICATION_INVALID", nameof(VerificationStatus), "The verification status is invalid.");

        var hasYear = GregorianYear.HasValue;
        var hasMonth = Month.HasValue;
        var hasDay = Day.HasValue;
        if (GregorianYear is < 1 or > 9999) Add("DATE_YEAR_INVALID", nameof(GregorianYear), "The Gregorian year must be between 1 and 9999.");
        if (Month is < 1 or > 12) Add("DATE_MONTH_INVALID", nameof(Month), "The month must be between 1 and 12.");
        if (Day is < 1 or > 31) Add("DATE_DAY_INVALID", nameof(Day), "The day must be between 1 and 31.");

        if (DomainValidation.IsKnown(Precision))
        {
            var componentsMatch = Precision switch
            {
                DatePrecision.Unknown => !hasYear && !hasMonth && !hasDay,
                DatePrecision.Year => hasYear && !hasMonth && !hasDay,
                DatePrecision.YearMonth => hasYear && hasMonth && !hasDay,
                DatePrecision.FullDate => hasYear && hasMonth && hasDay,
                _ => false,
            };
            if (!componentsMatch) Add("DATE_COMPONENTS_MISMATCH", nameof(Precision), "The date components do not match the precision.");
        }

        if (GregorianYear.HasValue && Month.HasValue && Day.HasValue && GregorianYear is >= 1 and <= 9999 && Month is >= 1 and <= 12 && Day is >= 1 and <= 31)
        {
            try { _ = new DateOnly(GregorianYear.Value, Month.Value, Day.Value); }
            catch (ArgumentOutOfRangeException) { Add("DATE_DAY_INVALID", nameof(Day), "The day is not valid for the Gregorian month."); }
        }

        if ((hasYear || hasMonth || hasDay) && GregorianBasis == GregorianBasis.None)
            Add("DATE_BASIS_REQUIRED", nameof(GregorianBasis), "Gregorian components require a basis.");
        if (!hasYear && GregorianBasis != GregorianBasis.None)
            Add("DATE_BASIS_WITHOUT_COMPONENTS", nameof(GregorianBasis), "A basis cannot be supplied without Gregorian components.");
        if (GregorianBasis == GregorianBasis.ExplicitGregorian && SourceCalendar != CalendarKind.Gregorian)
            Add("DATE_EXPLICIT_GREGORIAN_CALENDAR", nameof(SourceCalendar), "Explicit Gregorian values require the Gregorian calendar.");
        if (GregorianBasis == GregorianBasis.HumanConfirmedConversion && (SourceCalendar == CalendarKind.Gregorian || SourceCalendar == CalendarKind.Unknown))
            Add("DATE_CONVERSION_CALENDAR", nameof(SourceCalendar), "A confirmed conversion requires a non-Gregorian source calendar.");

        var hasVerifier = VerifiedByUserId.HasValue && VerifiedByUserId.Value != Guid.Empty;
        var hasVerifiedAt = VerifiedAtUtc.HasValue;
        if (VerificationStatus == VerificationStatus.Confirmed && (!hasVerifier || !hasVerifiedAt))
            Add("DATE_VERIFICATION_DETAILS_REQUIRED", nameof(VerificationStatus), "Confirmed dates require a verifier and time.");
        if (VerificationStatus != VerificationStatus.Confirmed && (VerifiedByUserId.HasValue || hasVerifiedAt))
            Add("DATE_VERIFICATION_DETAILS_UNEXPECTED", nameof(VerificationStatus), "Only confirmed dates may contain verification details.");
        if (GregorianBasis == GregorianBasis.HumanConfirmedConversion)
        {
            if (VerificationStatus != VerificationStatus.Confirmed || !hasVerifier || !hasVerifiedAt)
                Add("DATE_CONVERSION_NOT_CONFIRMED", nameof(VerificationStatus), "A conversion must be confirmed.");
            if (string.IsNullOrWhiteSpace(BasisNoteRaw))
                Add("DATE_CONVERSION_BASIS_REQUIRED", nameof(BasisNoteRaw), "A conversion requires its basis note.");
        }

        return issues;

        void Add(string code, string field, string message) => issues.Add(new DomainIssue(code, field, message));
    }

    public DateOnly? GetDateOrNull() =>
        Precision == DatePrecision.FullDate && Validate().Count == 0
            ? new DateOnly(GregorianYear!.Value, Month!.Value, Day!.Value)
            : null;
}
