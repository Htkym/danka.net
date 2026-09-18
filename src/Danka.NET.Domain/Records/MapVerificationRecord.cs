using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Records;

public sealed class MapVerificationRecord : Entity
{
    public Guid MapDocumentId { get; set; }
    public Guid SourceRevisionId { get; set; }
    public Guid ShapeId { get; set; }
    public Guid BurialSpaceId { get; set; }
    public string ContentDigest { get; set; } = "";
    public VerificationStatus Result { get; set; }
    public Guid CheckedByUserId { get; set; }
    public DateTimeOffset CheckedAtUtc { get; set; }
    public string? ReasonRaw { get; set; }
}
