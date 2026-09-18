using Danka.NET.Domain.Dates;

namespace Danka.NET.Domain.Memorial;

public sealed record MemorialInput(Guid DeceasedRecordId, string SecularName, string? DharmaName, HistoricalDate DeathDate, IReadOnlyList<RelatedHousehold> Households);
