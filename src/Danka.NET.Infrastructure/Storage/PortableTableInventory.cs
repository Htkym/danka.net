namespace Danka.NET.Infrastructure.Storage;

internal sealed record PortableTableInventory(string Table, string LogicalPath, long Rows, long DeletedRows,
    IReadOnlyDictionary<string, long> States, IReadOnlyList<PortableColumn> Columns);
