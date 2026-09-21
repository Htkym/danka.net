namespace Danka.NET.Infrastructure.Storage;

internal sealed record ArchiveTableCount(string Table, long Rows, long DeletedRows, IReadOnlyDictionary<string, long> States);
