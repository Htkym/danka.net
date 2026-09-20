namespace Danka.NET.Infrastructure.Storage;

internal sealed record PortableColumn(string Name, string SqliteType, bool IsNullable);
