using Zendiator;

namespace Danka.NET.Application;

public sealed class GetWorkspaceStatusHandler : IQueryHandler<GetWorkspaceStatus, WorkspaceStatus>
{
    public ValueTask<WorkspaceStatus> HandleAsync(GetWorkspaceStatus request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Business storage, authorization and recovery must pass their acceptance tests before use.
        return new(new WorkspaceStatus(false, "業務機能は準備中です。記録の保存・保護・復旧を確認するまで、実データは登録できません。"));
    }
}
