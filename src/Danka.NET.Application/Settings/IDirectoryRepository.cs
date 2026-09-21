using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Settings;

public interface IDirectoryRepository
{
    DatasetMetadata Metadata { get; }
    ValueTask<IReadOnlyList<BasicLookup>> ListLookupsAsync(CancellationToken cancellationToken);
    ValueTask<BasicLookup?> FindLookupAsync(Guid id, CancellationToken cancellationToken);
    void Add(BasicLookup lookup);
    void Update(BasicLookup lookup);
}
