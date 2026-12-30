using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Domain.Genealogy;

public sealed record FamilyMember(Guid Id, string NameRaw, string? ReadingRaw, string? DharmaNameRaw,
    string? DharmaReadingRaw, HistoricalDate? BirthDate, HistoricalDate? DeathDate, string? Age,
    string? RelationshipRaw, DateTimeOffset CreatedAtUtc, bool IsRepresentative, bool IsExternal)
{
    public string? RelationLabelRaw { get; init; }
    public override string ToString() => nameof(FamilyMember);
}

public sealed record FamilyConnection(Guid Id, Guid FirstPersonId, Guid SecondPersonId,
    KinshipKind Kind, LineageKind LineageKind, int SortOrder = 0);
