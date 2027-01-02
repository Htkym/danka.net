using Danka.NET.Domain.Maps;

namespace Danka.NET.Domain.Records;

public sealed class MapFacility
{
    public Guid MapRevisionId { get; set; }
    public Guid MarkerId { get; set; }
    public FacilityKind Kind { get; set; }
    public string? LabelRaw { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
}
