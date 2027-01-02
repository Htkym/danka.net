using System.Text.Json.Nodes;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal sealed class SqliteWorkspaceTransaction(DankaDbContext db, SqliteTransaction transaction, DatasetMetadata metadata,
    Guid? reader, UserAccess? actor, Action returnConnection, Action? release) : IWorkspaceTransaction, IWorkspaceReadSnapshot
{
    private int disposed;
    private bool committed;
    public UserAccess? Actor => actor;

    public ValueTask<UserAccess?> FinishAsync(CancellationToken cancellationToken)
    {
        if (reader is not { } id) throw new InvalidOperationException();
        transaction.Rollback();
        db.Database.UseTransaction(null);
        return ReadUserAccessAsync(id, cancellationToken);
    }

    public long ContentChangeSequence => metadata.ContentChangeSequence;
    public Guid DatasetId => metadata.DatasetId;
    public Danka.NET.Application.Import.ICsvImportRepository Imports { get; } = new SqliteCsvImportRepository(db);
    public IHouseholdRepository Households { get; } = new SqliteHouseholdRepository(db);
    public Danka.NET.Application.Genealogy.IGenealogyRepository Genealogy { get; } = new SqliteGenealogyRepository(db);
    public IPeopleRepository People { get; } = new SqlitePeopleRepository(db);
    public Danka.NET.Application.Memorial.IMemorialRepository Memorials { get; } = new SqliteMemorialRepository(db);
    public Danka.NET.Application.Burial.IBurialRepository Burials { get; } = new SqliteBurialRepository(db);
    public Danka.NET.Application.Maps.IMapRepository Maps { get; } = new SqliteMapRepository(db);
    public Danka.NET.Application.Tables.ITableRepository Tables { get; } = new SqliteTableRepository(db);
    public IProtectionRepository Protection { get; } = new SqliteProtectionRepository(db);
    public IAdminRepository Admin { get; } = new SqliteAdminRepository(db);
    public Danka.NET.Application.Settings.IDirectoryRepository Directory { get; } = new SqliteDirectoryRepository(db, metadata);

    public async ValueTask<UserAccess?> ReadUserAccessAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Set<AppUser>().AsNoTracking().Where(value => value.Id == userId)
            .Select(value => new UserAccess(value.Id, value.DisplayNameRaw, value.Role, value.Status, value.SecurityVersion))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async ValueTask<OperationReceipt?> FindReceiptAsync(Guid operationId, CancellationToken cancellationToken) =>
        await db.Set<OperationReceipt>().AsNoTracking().SingleOrDefaultAsync(value => value.OperationId == operationId, cancellationToken).ConfigureAwait(false);

    public void Commit(OperationReceipt receipt, IReadOnlyList<AuditEvent> audits, CancellationToken cancellationToken)
    {
        if (reader.HasValue || committed || audits.Count == 0) throw new InvalidOperationException("An active audited transaction is required.");
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            metadata.ContentChangeSequence = checked(metadata.ContentChangeSequence + 1);
            foreach (var audit in audits)
                if (!MergeAutoSave(audit)) db.Add(audit);
            db.Add(receipt);
            db.SaveChanges();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            committed = true;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new UseCaseException("CONFLICT", "保存先の内容が変更されています。入力を保持したまま最新の内容を確認してください。");
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            throw new UseCaseException("CONSTRAINT_FAILED", "関連する記録または入力の整合性を確認してください。変更は保存されていません。");
        }
    }

    private bool MergeAutoSave(AuditEvent audit)
    {
        if (!AutoSaveScope.IsActive || audit.Action != "Update") return false;
        var last = db.Set<AuditEvent>().Where(e => e.EntityId == audit.EntityId && e.EntityType == audit.EntityType)
            .OrderByDescending(e => e.Sequence).FirstOrDefault();
        if (last is not { Action: "Update" } || last.ActorUserId != audit.ActorUserId ||
            last.OccurredAtUtc > audit.OccurredAtUtc || audit.OccurredAtUtc - last.OccurredAtUtc > TimeSpan.FromSeconds(60))
            return false;
        if (JsonNode.Parse(last.BeforeAfterJson) is not JsonObject previous ||
            previous["autoSave"]?.GetValueKind() != System.Text.Json.JsonValueKind.True ||
            previous["changes"] is not JsonObject original || !original.ContainsKey("before") ||
            JsonNode.Parse(audit.BeforeAfterJson) is not JsonObject latest ||
            latest["changes"] is not JsonObject changes || !changes.ContainsKey("after"))
            return false;
        changes["before"] = original["before"]?.DeepClone();
        last.BeforeAfterJson = latest.ToJsonString();
        last.OccurredAtUtc = audit.OccurredAtUtc;
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        var connection = db.Database.GetDbConnection();
        try
        {
            try { await transaction.DisposeAsync().ConfigureAwait(false); }
            finally { await db.DisposeAsync().ConfigureAwait(false); }
            returnConnection();
        }
        catch
        {
            connection.Dispose();
            throw;
        }
        finally { release?.Invoke(); }
    }

    public void CommitMaintenance(IReadOnlyList<AuditEvent> audits, CancellationToken cancellationToken)
    {
        if (reader.HasValue || committed || audits.Count == 0) throw new InvalidOperationException("An active audited maintenance transaction is required.");
        cancellationToken.ThrowIfCancellationRequested();
        db.AddRange(audits);
        db.ChangeTracker.DetectChanges();
        foreach (var entry in db.ChangeTracker.Entries().Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (entry.Entity is MaintenanceRun && entry.State is EntityState.Added or EntityState.Modified) continue;
            if (entry.Entity is AuditEvent && entry.State == EntityState.Added) continue;
            throw new InvalidOperationException("Maintenance cannot modify business records or existing audit events.");
        }
        db.SaveChanges();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        committed = true;
    }
}
