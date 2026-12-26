namespace Danka.NET.Application.Storage;

public interface IWorkspaceTransactionFactory
{
    ValueTask<IWorkspaceReadSnapshot> BeginReadAsync(Guid userId, CancellationToken cancellationToken);
    ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken);
}
