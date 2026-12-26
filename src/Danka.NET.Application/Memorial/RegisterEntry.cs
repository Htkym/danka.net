using Danka.NET.Domain.Dates;

namespace Danka.NET.Application.Memorial;

public sealed record RegisterEntry(Guid Id, long Revision, string SecularName, string? DharmaName,
    HistoricalDate DeathDate, string? AgeLabel, string? Age)
{
    public override string ToString() => nameof(RegisterEntry);
}
