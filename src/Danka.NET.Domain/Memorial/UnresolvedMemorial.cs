namespace Danka.NET.Domain.Memorial;

public sealed record UnresolvedMemorial(Guid DeceasedRecordId, IReadOnlyList<string> Reasons);
