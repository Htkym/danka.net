namespace Danka.NET.Infrastructure.Protection;

/// <summary>Writes one logical file directly to the protected archive; no plaintext staging file is required.</summary>
internal sealed record ArchiveSourceEntry(string Name, Func<Stream, CancellationToken, Task> WriteAsync);
