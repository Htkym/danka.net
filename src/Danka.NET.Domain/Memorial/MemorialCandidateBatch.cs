namespace Danka.NET.Domain.Memorial;

public sealed record MemorialCandidateBatch(int TargetYear, Guid RuleSetId, int RuleVersion, long InputContentSequence, DateTimeOffset GeneratedAtUtc, IReadOnlyList<MemorialCandidate> Candidates, IReadOnlyList<UnresolvedMemorial> UnresolvedRecords);
