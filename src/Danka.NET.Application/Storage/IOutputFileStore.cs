namespace Danka.NET.Application.Storage;

/// <summary>Stages a user-selected output alongside its destination; promotion never replaces an existing file.</summary>
public interface IOutputFileStore
{
    ValueTask<IStagedOutputFile> StageAsync(string destination, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken);
}
