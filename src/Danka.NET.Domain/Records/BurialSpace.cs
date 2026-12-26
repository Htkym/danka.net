using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Records;

public sealed class BurialSpace : SoftDeletableEntity, ICsvImportedRecord
{
    public Guid? ImportBatchId { get; set; }
    public Guid BurialSiteId { get; set; }
    public Guid NumberingScopeNodeId { get; set; }
    public string CodeSearchKey { get; set; } = "";
    public string CodeRaw { get; set; } = "";
    public string CodeKey { get; set; } = "";
    public BurialSpaceKind Kind { get; set; }
    public UsageStatus UsageStatus { get; set; }
    public VerificationStatus CheckStatus { get; set; }
    public string? CheckReasonRaw { get; set; }
    public Guid? CheckedByUserId { get; set; }
    public DateTimeOffset? CheckedAtUtc { get; set; }
    public RestrictionStatus RestrictionStatus { get; set; } = RestrictionStatus.Unknown;
    public string? RestrictionNoteRaw { get; set; }
    public string? NoteRaw { get; set; }
}
