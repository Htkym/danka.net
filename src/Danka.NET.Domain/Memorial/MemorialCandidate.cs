namespace Danka.NET.Domain.Memorial;

public sealed record MemorialCandidate(Guid DeceasedRecordId, Guid RuleItemId, string SecularName, string? DharmaName, IReadOnlyList<RelatedHousehold> Households, string MemorialLabel, int DeathYear, int YearOffset, DateOnly? TheoreticalDate, DateResolution DateResolution, IReadOnlyList<string> ReviewReasons);
