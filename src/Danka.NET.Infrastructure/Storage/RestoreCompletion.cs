namespace Danka.NET.Infrastructure.Storage;

internal sealed record RestoreCompletion(int FormatVersion, Guid OperationId, Guid GenerationId, string GenerationSha256, string KeyRingSha256);
