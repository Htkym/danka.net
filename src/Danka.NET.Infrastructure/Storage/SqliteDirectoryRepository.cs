using Danka.NET.Application.Settings;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteDirectoryRepository(DankaDbContext db, DatasetMetadata metadata) : IDirectoryRepository
{
    public DatasetMetadata Metadata => metadata;
    public async ValueTask<IReadOnlyList<BasicLookup>> ListLookupsAsync(CancellationToken cancellationToken) =>
        await db.Set<BasicLookup>().OrderBy(value => value.Kind).ThenBy(value => value.SortOrder).ThenBy(value => value.Code)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
    public async ValueTask<BasicLookup?> FindLookupAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<BasicLookup>().SingleOrDefaultAsync(value => value.Id == id, cancellationToken).ConfigureAwait(false);
    public void Add(BasicLookup lookup) => db.Add(lookup);
    public void Update(BasicLookup lookup) => db.Entry(lookup).Property(value => value.Revision).IsModified = true;
}
