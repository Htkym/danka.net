using Danka.NET.Application.Memorial;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Maps;

namespace Danka.NET.Application.Export;

public abstract record ReportPdf(string TemplateId, int RowCount)
{
    public sealed override string ToString() => TemplateId;
}

public sealed record FamilyPrintCard(double X, double Y, string Caption, string Name, string? Reading,
    string? DharmaName, string? DharmaReading, string Dates)
{
    public override string ToString() => nameof(FamilyPrintCard);
}

public sealed record FamilyOfficeCopy(string? HouseholdCode, IReadOnlyList<string> Notes)
{
    public override string ToString() => nameof(FamilyOfficeCopy);
}

public sealed record FamilyTreePdf(string HouseholdName, string TempleName, DateOnly IssuedOn,
    IReadOnlyList<FamilyPrintCard> Cards, IReadOnlyList<FamilySegment> Segments, IReadOnlyList<FamilyLabel> Labels,
    double? UnlinkedHeadingY, FamilyOfficeCopy? Office = null)
    : ReportPdf("family-tree", Cards.Count);

public sealed record DaySchedulePdf(string SecularName, DateOnly DeathDate, IReadOnlyList<(string Label, DateOnly Date)> Days,
    string? DharmaName = null, string? DharmaReading = null, string? SecularReading = null)
    : ReportPdf("day-schedule", Days.Count);

public sealed record DeathRegisterPdf(bool Vertical, IReadOnlyList<RegisterEntry> Entries)
    : ReportPdf(Vertical ? "death-register-vertical" : "death-register", Entries.Count);

public sealed record MemorialLine(string SecularName, string? DharmaName, string Households, string Label, DateOnly? Due, string Review)
{
    public override string ToString() => nameof(MemorialLine);
}

public sealed record MemorialListPdf(int TargetYear, int RuleVersion, IReadOnlyList<MemorialLine> Lines)
    : ReportPdf("memorial-list", Lines.Count);

public sealed record AddressLabelsPdf(IReadOnlyList<MemorialAddress> Addresses) : ReportPdf("address-label", Addresses.Count);

public sealed record NumberedPlot(MapRectangle Bounds, string Code, double RotationDegrees = 0, MapPolygon? Polygon = null, bool IsStructure = false);

public sealed record InternalMapMarker(FacilityKind Kind, MapPoint Position, string? LabelRaw = null);

public sealed record InternalMapBackground(byte[] Png, double Scale, MapPoint Offset);

public sealed record InternalMapPdf(string Name, int Version, bool Draft, double Width, double Height, IReadOnlyList<NumberedPlot> Plots,
    IReadOnlyList<InternalMapMarker>? Markers = null, MapRectangle? Area = null, InternalMapBackground? Background = null)
    : ReportPdf("internal-map", Plots.Count)
{
    internal StoredAsset? Image { get; init; }
}

public interface IReportPdfRenderer
{
    byte[] Render(ReportPdf report, CancellationToken cancellationToken = default);
}
