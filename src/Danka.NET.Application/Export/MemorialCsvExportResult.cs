namespace Danka.NET.Application.Export;
public sealed record MemorialCsvExportResult(int CandidateRows, int UnresolvedRows, long InputContentSequence, long BytesWritten);
