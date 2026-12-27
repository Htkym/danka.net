using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

public sealed class SqliteWorkspaceTransactionFactory(EncryptedDatasetDatabase database) : IWorkspaceTransactionFactory
{
    public async ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken) =>
        await OpenAsync(null, null, cancellationToken).ConfigureAwait(false);

    public async ValueTask<IWorkspaceReadSnapshot> BeginReadAsync(Guid userId, CancellationToken cancellationToken) =>
        await OpenAsync(userId, null, cancellationToken).ConfigureAwait(false);

    internal async ValueTask<SqliteWorkspaceTransaction> OpenAsync(Guid? reader, Action? release, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var (connection, owner) = database.Rent();
        SqliteTransaction? transaction = null;
        DankaDbContext? db = null;
        try
        {
            db = database.CreateContext(connection);
            transaction = connection.BeginTransaction(deferred: reader.HasValue);
            db.Database.UseTransaction(transaction);
            DatasetMetadata metadata;
            UserAccess? actor = null;
            if (reader.HasValue)
            {
                db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
                var row = await (from data in db.Set<DatasetMetadata>()
                                 from user in db.Set<AppUser>().Where(u => u.Id == reader.Value).DefaultIfEmpty()
                                 select new { Data = data, Actor = user == null ? null : new UserAccess(user.Id, user.DisplayNameRaw, user.Role, user.Status, user.SecurityVersion) })
                    .SingleAsync(token).ConfigureAwait(false);
                metadata = row.Data;
                actor = row.Actor;
            }
            else metadata = await db.Set<DatasetMetadata>().SingleAsync(token).ConfigureAwait(false);
            if (metadata.DatasetId != database.DatasetId || metadata.SchemaVersion != database.SchemaVersion || metadata.SearchNormalizationVersion != (database.SchemaVersion < 3 ? 1 : 2))
                throw new UseCaseException("DATASET_INVALID", "保存データの識別または形式を確認できません。");
            return new(db, transaction, metadata, reader, actor, () => database.Return(connection, owner), release);
        }
        catch
        {
            transaction?.Dispose();
            db?.Dispose();
            connection.Dispose();
            throw;
        }
    }
}
