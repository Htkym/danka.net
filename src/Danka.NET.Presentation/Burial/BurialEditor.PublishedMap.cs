using Danka.NET.Application.Maps;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Burial;

public sealed partial class BurialEditor
{
    internal Func<Guid, PublishedMapTarget, CancellationToken, Task<bool>>? NavigateToPublishedMapAsync { get; set; }

    public void SelectPublishedMapTarget(PublishedMapTarget? target)
    {
        SelectedPublishedMapTarget = target is not null && PublishedMapTargets.Contains(target) ? target : null;
    }

    [Command(CanExecute = nameof(CanRead))]
    private Task RefreshPublishedMapTargetsAsync(CancellationToken cancellationToken) => RunAsync(Danka.NET.Application.Security.Permission.Read, async (lease, token) =>
    {
        var space = SelectedSpace;
        if (space is null) return;
        var result = space.IsDeleted ? null : await Application.SendAsync(new GetPublishedMapTargets(space.Id), token);
        Apply(lease, () => SetPublishedMapTargets(result));
    }, cancellationToken);

    [Command(CanExecute = nameof(CanOpenPublishedMap))]
    private async Task OpenPublishedMapAsync(CancellationToken cancellationToken)
    {
        var space = SelectedSpace;
        var target = SelectedPublishedMapTarget;
        var navigate = NavigateToPublishedMapAsync;
        if (space is null || space.IsDeleted || target is null || navigate is null || !PublishedMapTargets.Contains(target)) return;
        await navigate(space.Id, target, cancellationToken);
    }

    private void SetPublishedMapTargets(PublishedMapTargets? result)
    {
        PublishedMapTargets.Clear();
        SelectedPublishedMapTarget = null;
        if (result is null) { PublishedMapStatusText = "削除済みの区画は公開地図で表示できません。"; return; }
        foreach (var target in result.Targets) PublishedMapTargets.Add(target);
        PublishedMapStatusText = result.State switch
        {
            PublishedMapTargetState.Found => $"公開地図が{result.Targets.Count}件あります。表示する地図を選択してください。",
            PublishedMapTargetState.MapNotRegistered => "台帳には区画がありますが、地図には登録されていません。",
            _ => "この区画を表示できる公開地図はありません。"
        };
    }

    private void ClearPublishedMapTargets()
    {
        PublishedMapTargets.Clear();
        SelectedPublishedMapTarget = null;
        PublishedMapStatusText = string.Empty;
    }
}
