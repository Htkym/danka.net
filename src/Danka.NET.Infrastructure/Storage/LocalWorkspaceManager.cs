using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Owns one open workspace and drains all started operations before releasing its keys and file lock.</summary>
public sealed class LocalWorkspaceManager(WorkspaceBootstrap bootstrap, PasswordCredentials passwords, TimeProvider? timeProvider = null)
    : IWorkspaceLifecycle, IWorkspaceTransactionFactory, IAuthenticationGateway, IAssetStore, IAsyncDisposable
{
    private readonly object gate = new();
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private WorkspaceHandle? workspace;
    private bool opening, closing, isDemo;
    private int activeOperations;
    private Task? closeTask;

    public bool IsOpen { get { lock (gate) return !closing && workspace is not null; } }
    public bool IsDemo { get { lock (gate) return !closing && workspace is not null && isDemo; } }

    public async ValueTask<WorkspaceCreationResult> CreateAsync(string directory, WorkspaceSetup setup, CancellationToken cancellationToken = default)
    {
        ReserveOpening();
        WorkspaceHandle? candidate = null;
        try
        {
            var created = await bootstrap.CreateAsync(directory, setup, cancellationToken).ConfigureAwait(false);
            candidate = created.Workspace;
            Attach(candidate, setup.IsDemo);
            candidate = null;
            return new(created.RecoveryCode);
        }
        finally { candidate?.Dispose(); FinishOpening(); }
    }

    public async ValueTask<WorkspaceCreationResult> RestoreAsync(string directory, WorkspaceRestoreSetup setup, CancellationToken cancellationToken = default,
        Func<string, CancellationToken, ValueTask<bool>>? confirmRecoveryCode = null)
    {
        ReserveOpening();
        try
        {
            var restored = await Task.Run(async () => await bootstrap.RestoreCoreAsync(directory, setup, (candidate, demo, publish) =>
            {
                lock (gate)
                {
                    EnsureNotClosing();
                    // Publication and ownership transfer are indivisible with respect to DisposeAsync.
                    // All cancellation checks and fallible data reads precede this point.
                    publish(); workspace = candidate; isDemo = demo;
                }
            }, cancellationToken, confirmRecoveryCode).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            return new(restored.RecoveryCode, restored.RecoveryCodeAcknowledged);
        }
        finally { FinishOpening(); }
    }

    public async ValueTask OpenAsync(string directory, CancellationToken cancellationToken = default)
    {
        ReserveOpening();
        WorkspaceHandle? candidate = null;
        try
        {
            candidate = await bootstrap.OpenAsync(directory, cancellationToken).ConfigureAwait(false);
            await using var db = candidate.Database.OpenContext();
            var demo = await db.Set<DatasetMetadata>().Select(value => value.IsDemo).SingleAsync(cancellationToken).ConfigureAwait(false);
            Attach(candidate, demo);
            candidate = null;
        }
        finally { candidate?.Dispose(); FinishOpening(); }
    }

    public async ValueTask<UserAccess?> AuthenticateAsync(string loginName, string password, CancellationToken cancellationToken)
    {
        var current = Acquire();
        try
        {
            using var gateway = new SqliteAuthenticationGateway(current.Database, passwords, clock);
            return await gateway.AuthenticateAsync(loginName, password, cancellationToken).ConfigureAwait(false);
        }
        finally { Release(); }
    }

    public async ValueTask<UserAccess?> AuthenticateAutomaticallyAsync(CancellationToken cancellationToken)
    {
        var current = Acquire();
        try
        {
            using var gateway = new SqliteAuthenticationGateway(current.Database, passwords, clock);
            return await gateway.AuthenticateAutomaticallyAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { Release(); }
    }

    public async ValueTask UpgradeAsync(string directory, string administratorLogin, string administratorPassword, CancellationToken cancellationToken = default)
    {
        ReserveOpening();
        WorkspaceHandle? candidate = null;
        try
        {
            candidate = await bootstrap.UpgradeAsync(directory, administratorLogin, administratorPassword, cancellationToken).ConfigureAwait(false);
            await using var db = candidate.Database.OpenContext();
            var demo = await db.Set<DatasetMetadata>().Select(value => value.IsDemo).SingleAsync(cancellationToken).ConfigureAwait(false);
            Attach(candidate, demo); candidate = null;
        }
        finally { candidate?.Dispose(); FinishOpening(); }
    }

    public async ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken)
    {
        var current = Acquire();
        try
        {
            var transaction = await new SqliteWorkspaceTransactionFactory(current.Database).BeginAsync(cancellationToken).ConfigureAwait(false);
            return new LeasedTransaction(transaction, this);
        }
        catch { Release(); throw; }
    }

    public async ValueTask<StoredAsset> WriteAsync(Guid assetId, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default)
    {
        var current = Acquire();
        try { return await new EncryptedAssetStore(Path.Combine(current.GenerationDirectory, "assets"), current.Keys).WriteAsync(assetId, plaintext, cancellationToken).ConfigureAwait(false); }
        finally { Release(); }
    }

    public async ValueTask<byte[]> ReadAsync(StoredAsset asset, CancellationToken cancellationToken = default)
    {
        var current = Acquire();
        try { return await new EncryptedAssetStore(Path.Combine(current.GenerationDirectory, "assets"), current.Keys).ReadAsync(asset, cancellationToken).ConfigureAwait(false); }
        finally { Release(); }
    }

    // A maintenance operation borrows the existing workspace; it never disposes shared keys or services.
    internal async ValueTask<T> UseWorkspaceAsync<T>(Func<WorkspaceHandle, CancellationToken, ValueTask<T>> action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = Acquire();
        try { return await action(current, cancellationToken).ConfigureAwait(false); }
        finally { Release(); }
    }

    private void ReserveOpening()
    {
        lock (gate)
        {
            EnsureNotClosing();
            if (opening || workspace is not null) throw new UseCaseException("WORKSPACE_ALREADY_OPEN", "保存先を変更する場合は、アプリを終了してから開き直してください。");
            opening = true;
            activeOperations++;
        }
    }

    private void Attach(WorkspaceHandle candidate, bool demo)
    {
        lock (gate) { EnsureNotClosing(); workspace = candidate; isDemo = demo; }
    }

    private void FinishOpening()
    {
        lock (gate) { opening = false; Release(); }
    }

    private WorkspaceHandle Acquire()
    {
        lock (gate)
        {
            EnsureNotClosing();
            if (workspace is null) throw new UseCaseException("WORKSPACE_REQUIRED", "保存先を開くか、新規作成してください。");
            activeOperations++;
            return workspace;
        }
    }

    private void Release()
    {
        lock (gate)
        {
            activeOperations--;
            if (closing && activeOperations == 0) drained.TrySetResult();
        }
    }

    private void EnsureNotClosing()
    {
        if (closing) throw new UseCaseException("WORKSPACE_CLOSING", "保存先の処理を終了しています。");
    }

    public ValueTask DisposeAsync()
    {
        lock (gate)
        {
            if (closeTask is not null) return new(closeTask);
            closing = true;
            if (activeOperations == 0) drained.TrySetResult();
            closeTask = CloseAsync();
            return new(closeTask);
        }
    }

    private async Task CloseAsync()
    {
        await drained.Task.ConfigureAwait(false);
        workspace?.Dispose();
    }

    private sealed class LeasedTransaction(IWorkspaceTransaction inner, LocalWorkspaceManager owner) : IWorkspaceTransaction
    {
        private int disposed;
        public long ContentChangeSequence => inner.ContentChangeSequence;
        public Guid DatasetId => inner.DatasetId;
        public IHouseholdRepository Households => inner.Households;
        public IPeopleRepository People => inner.People;
        public Danka.NET.Application.Memorial.IMemorialRepository Memorials => inner.Memorials;
        public Danka.NET.Application.Burial.IBurialRepository Burials => inner.Burials;
        public Danka.NET.Application.Maps.IMapRepository Maps => inner.Maps;
        public IProtectionRepository Protection => inner.Protection;
        public IAdminRepository Admin => inner.Admin;
        public Danka.NET.Application.Settings.IDirectoryRepository Directory => inner.Directory;
        public ValueTask<UserAccess?> ReadUserAccessAsync(Guid userId, CancellationToken cancellationToken) => inner.ReadUserAccessAsync(userId, cancellationToken);
        public ValueTask<OperationReceipt?> FindReceiptAsync(Guid operationId, CancellationToken cancellationToken) => inner.FindReceiptAsync(operationId, cancellationToken);
        public void Commit(OperationReceipt receipt, IReadOnlyList<AuditEvent> audits, CancellationToken cancellationToken) => inner.Commit(receipt, audits, cancellationToken);
        public void CommitMaintenance(IReadOnlyList<AuditEvent> audits, CancellationToken cancellationToken) => inner.CommitMaintenance(audits, cancellationToken);
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { await inner.DisposeAsync().ConfigureAwait(false); }
            finally { owner.Release(); }
        }
    }
}
