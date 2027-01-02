using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Storage;

public interface IReadOnlyWorkspaceTransaction : IAsyncDisposable
{
    long ContentChangeSequence { get; }
    Guid DatasetId { get; }
    Danka.NET.Application.Import.ICsvImportRepository Imports { get; }
    IHouseholdRepository Households { get; }
    Danka.NET.Application.Genealogy.IGenealogyRepository Genealogy { get; }
    IPeopleRepository People { get; }
    Danka.NET.Application.Tables.ITableRepository Tables { get; }
    Danka.NET.Application.Memorial.IMemorialRepository Memorials { get; }
    Danka.NET.Application.Burial.IBurialRepository Burials { get; }
    Danka.NET.Application.Maps.IMapRepository Maps { get; }
    IProtectionRepository Protection { get; }
    IAdminRepository Admin { get; }
    Danka.NET.Application.Settings.IDirectoryRepository Directory { get; }
    ValueTask<UserAccess?> ReadUserAccessAsync(Guid userId, CancellationToken cancellationToken);
    ValueTask<OperationReceipt?> FindReceiptAsync(Guid operationId, CancellationToken cancellationToken);
}

public interface IWorkspaceReadSnapshot : IReadOnlyWorkspaceTransaction
{
    UserAccess? Actor { get; }
    ValueTask<UserAccess?> FinishAsync(CancellationToken cancellationToken);
}

public interface IWorkspaceTransaction : IReadOnlyWorkspaceTransaction
{
    void Commit(OperationReceipt receipt, IReadOnlyList<AuditEvent> audits, CancellationToken cancellationToken);
    /// <summary>Commits maintenance records and audits only, without advancing the business content sequence.</summary>
    void CommitMaintenance(IReadOnlyList<AuditEvent> audits, CancellationToken cancellationToken);
}
