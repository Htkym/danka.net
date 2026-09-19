using Danka.NET.Application.Storage;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

public sealed class SqliteWorkspaceTransactionFactory(EncryptedDatasetDatabase database) : IWorkspaceTransactionFactory
{
    public async ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var db = database.OpenContext();
        try
        {
            // SQLite's non-deferred BEGIN IMMEDIATE reserves the writer before reading authority or receipts.
            var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var metadata = await db.Set<Domain.Records.DatasetMetadata>().SingleAsync(cancellationToken).ConfigureAwait(false);
            return new SqliteWorkspaceTransaction(db, transaction, metadata);
        }
        catch { await db.DisposeAsync().ConfigureAwait(false); throw; }
    }
}
