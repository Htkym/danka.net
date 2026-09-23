using System.Collections.ObjectModel;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Danka.NET.Presentation.Burial;
using Danka.NET.Presentation.Deceased;
using Danka.NET.Presentation.People;
using Zen.Mvvm;

namespace Danka.NET.Presentation;

public sealed partial class WorkspaceViewModel
{
    public ObservableCollection<PersonDetails> HouseholdPeople { get; } = [];
    public ObservableCollection<DeceasedDetails> HouseholdDeceased { get; } = [];
    public ObservableCollection<BurialSpaceDetails> HouseholdBurialSpaces { get; } = [];

    [Observable] public partial bool HasMoreHouseholdPeople { get; private set; }
    [Observable] public partial bool HasMoreHouseholdDeceased { get; private set; }
    [Observable] public partial bool HasMoreHouseholdBurialSpaces { get; private set; }

    public Task RefreshHouseholdRelationsAsync(CancellationToken cancellationToken = default) => RunAsync(async token =>
    {
        var lease = _session.Capture(Permission.Read);
        await ReadHouseholdRelationsAsync(lease, token);
    }, cancellationToken);

    public Task LoadMoreHouseholdPeopleAsync(CancellationToken cancellationToken = default) => RunAsync(async token =>
    {
        if (SelectedHousehold is not { } household || !HasMoreHouseholdPeople) return;
        var lease = _session.Capture(Permission.Read);
        var values = await _application.SendAsync(new GetPeople(HouseholdId: household.Id, Skip: HouseholdPeople.Count, Take: 100), token);
        _session.EnsureCurrent(lease);
        if (SelectedHousehold?.Id != household.Id || _viewOwnerId != lease.User.UserId) return;
        foreach (var value in values) HouseholdPeople.Add(value);
        HasMoreHouseholdPeople = values.Count == 100;
    }, cancellationToken);

    public Task LoadMoreHouseholdDeceasedAsync(CancellationToken cancellationToken = default) => RunAsync(async token =>
    {
        if (SelectedHousehold is not { } household || !HasMoreHouseholdDeceased) return;
        var lease = _session.Capture(Permission.Read);
        var values = await _application.SendAsync(new GetDeceasedRecords(HouseholdId: household.Id, Skip: HouseholdDeceased.Count, Take: 100), token);
        _session.EnsureCurrent(lease);
        if (SelectedHousehold?.Id != household.Id || _viewOwnerId != lease.User.UserId) return;
        foreach (var value in values) HouseholdDeceased.Add(value);
        HasMoreHouseholdDeceased = values.Count == 100;
    }, cancellationToken);

    public Task LoadMoreHouseholdBurialSpacesAsync(CancellationToken cancellationToken = default) => RunAsync(async token =>
    {
        if (SelectedHousehold is not { } household || !HasMoreHouseholdBurialSpaces) return;
        var lease = _session.Capture(Permission.Read);
        var values = await _application.SendAsync(new GetBurialSpaces(HouseholdId: household.Id, Skip: HouseholdBurialSpaces.Count, Take: 100), token);
        _session.EnsureCurrent(lease);
        if (SelectedHousehold?.Id != household.Id || _viewOwnerId != lease.User.UserId) return;
        foreach (var value in values) HouseholdBurialSpaces.Add(value);
        HasMoreHouseholdBurialSpaces = values.Count == 100;
    }, cancellationToken);

    public Task<bool> OpenHouseholdPersonAsync(Guid personId, CancellationToken cancellationToken = default) => OpenHouseholdRelatedAsync(
        personId, HouseholdPeople, async (id, token) => await _application.SendAsync(new GetPerson(id), token),
        static (person, householdId, _) => Task.FromResult(!person.IsDeleted && person.Households.Any(link => link.HouseholdId == householdId)),
        async (editor, person, token) => await ((PeopleEditor)editor).SelectPersonAsync(person, token), cancellationToken);

    public Task<bool> OpenHouseholdDeceasedAsync(Guid deceasedId, CancellationToken cancellationToken = default) => OpenHouseholdRelatedAsync(
        deceasedId, HouseholdDeceased, async (id, token) => await _application.SendAsync(new GetDeceased(id), token),
        static (deceased, householdId, _) => Task.FromResult(!deceased.IsDeleted && deceased.Households.Any(link => link.HouseholdId == householdId)),
        async (editor, deceased, token) => await ((DeceasedEditor)editor).SelectDeceasedAsync(deceased, token), cancellationToken);

    public Task<bool> OpenHouseholdBurialSpaceAsync(Guid spaceId, CancellationToken cancellationToken = default) => OpenHouseholdRelatedAsync(
        spaceId, HouseholdBurialSpaces, async (id, token) => await _application.SendAsync(new GetBurialSpace(id), token),
        IsRelatedBurialSpaceAsync,
        async (editor, space, token) => await OpenBurialSpaceAsync((BurialEditor)editor, space, token), cancellationToken);

    private async Task<bool> OpenHouseholdRelatedAsync<T>(Guid id, ObservableCollection<T> visible,
        Func<Guid, CancellationToken, Task<T?>> read, Func<T, Guid, CancellationToken, Task<bool>> belongsToHousehold,
        Func<WorkspaceEditor, T, CancellationToken, Task<bool>> select, CancellationToken cancellationToken) where T : class
    {
        if (!IsPrivateVisible || ActiveEditor is not null || SelectedHousehold is not { } household || id == Guid.Empty
            || !visible.Any(value => GetRelatedId(value) == id)) return false;
        var tab = Tabs.FirstOrDefault(value => typeof(T) == typeof(PersonDetails) && value.Editor is PeopleEditor
            || typeof(T) == typeof(DeceasedDetails) && value.Editor is DeceasedEditor
            || typeof(T) == typeof(BurialSpaceDetails) && value.Editor is BurialEditor);
        if (tab?.Editor is not { } editor) return false;
        var accepted = false;
        await RunAsync(async token =>
        {
            var lease = _session.Capture(Permission.Read);
            var exact = await read(id, token);
            token.ThrowIfCancellationRequested();
            _session.EnsureCurrent(lease);
            if (SelectedHousehold?.Id != household.Id || exact is null || !await belongsToHousehold(exact, household.Id, token))
                throw new UseCaseException("RELATED_RECORD_CHANGED", "関連する記録が変更されました。世帯の関連一覧を更新してください。");
            _session.EnsureCurrent(lease);
            await editor.ActivateAsync();
            try
            {
                await editor.RefreshAsync(token);
                if (!await ResolveUnsavedAsync(token)) return;
                var currentHousehold = await _application.SendAsync(new GetHousehold(household.Id), token);
                var currentTarget = await read(id, token);
                if (currentHousehold is null || currentHousehold.IsDeleted || currentTarget is null
                    || !await belongsToHousehold(currentTarget, household.Id, token))
                    throw new UseCaseException("RELATED_RECORD_CHANGED", "関連する記録が変更されました。世帯の関連一覧を更新してください。");
                if (!await select(editor, currentTarget, token)) return;
                _session.EnsureCurrent(lease);
                SelectedTab = tab;
                accepted = true;
            }
            finally
            {
                if (!accepted) await editor.DeactivateAsync();
            }
        }, cancellationToken);
        return accepted;
    }

    private static Guid GetRelatedId<T>(T value) => value switch
    {
        PersonDetails person => person.Id,
        DeceasedDetails deceased => deceased.Id,
        BurialSpaceDetails space => space.Id,
        _ => Guid.Empty
    };

    private async Task<bool> OpenBurialSpaceAsync(BurialEditor editor, BurialSpaceDetails space, CancellationToken token)
    {
        var site = editor.Sites.FirstOrDefault(value => value.Id == space.Input.BurialSiteId);
        if (site is null) throw new UseCaseException("RELATED_RECORD_CHANGED", "区画の施設が見つかりません。世帯の関連一覧を更新してください。");
        if (!await editor.SelectSiteAsync(site, token)) return false;
        return await editor.SelectSpaceAsync(space, token, refreshIfSelected: true, useProvidedDetails: true);
    }

    private async Task<bool> IsRelatedBurialSpaceAsync(BurialSpaceDetails space, Guid householdId, CancellationToken token)
    {
        if (space.IsDeleted) return false;
        if (space.Rights.Any(right => right.Status == CurrentRecordStatus.Current && right.Input.HouseholdId == householdId)) return true;
        foreach (var interment in space.Interments.Where(value => value.Status == CurrentRecordStatus.Current))
        {
            var deceased = await _application.SendAsync(new GetDeceased(interment.Input.DeceasedRecordId), token);
            if (deceased is { IsDeleted: false } && deceased.Households.Any(link => link.HouseholdId == householdId)) return true;
        }
        return false;
    }

    private async Task ReadHouseholdRelationsAsync(SessionLease lease, CancellationToken token)
    {
        if (SelectedHousehold is not { } household) { ClearHouseholdRelations(); return; }
        var people = await _application.SendAsync(new GetPeople(HouseholdId: household.Id, Take: 100), token);
        var deceased = await _application.SendAsync(new GetDeceasedRecords(HouseholdId: household.Id, Take: 100), token);
        var spaces = await _application.SendAsync(new GetBurialSpaces(HouseholdId: household.Id, Take: 100), token);
        token.ThrowIfCancellationRequested();
        _session.EnsureCurrent(lease);
        if (SelectedHousehold?.Id != household.Id || _viewOwnerId != lease.User.UserId) return;
        Replace(HouseholdPeople, people);
        Replace(HouseholdDeceased, deceased);
        Replace(HouseholdBurialSpaces, spaces);
        HasMoreHouseholdPeople = people.Count == 100;
        HasMoreHouseholdDeceased = deceased.Count == 100;
        HasMoreHouseholdBurialSpaces = spaces.Count == 100;
    }

    private void ClearHouseholdRelations()
    {
        HouseholdPeople.Clear(); HouseholdDeceased.Clear(); HouseholdBurialSpaces.Clear();
        HasMoreHouseholdPeople = HasMoreHouseholdDeceased = HasMoreHouseholdBurialSpaces = false;
    }
}
