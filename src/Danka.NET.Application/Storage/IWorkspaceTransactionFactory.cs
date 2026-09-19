namespace Danka.NET.Application.Storage;

public interface IWorkspaceTransactionFactory
{
    ValueTask<IWorkspaceTransaction> BeginAsync(CancellationToken cancellationToken);
}
