namespace Danka.NET.Application.Ledger;

public sealed record HouseholdSaveResult(Guid HouseholdId, long Revision, long ContentChangeSequence);
