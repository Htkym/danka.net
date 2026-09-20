namespace Danka.NET.Application.Ledger;

public sealed record LedgerSaveResult(Guid Id, long Revision, long ContentChangeSequence);
