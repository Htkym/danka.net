using System.Collections.ObjectModel;
using System.ComponentModel;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Settings;
using Danka.NET.Domain.Records;
using Zen.Mvvm;

namespace Danka.NET.Presentation;

public sealed partial class WorkspaceViewModel
{
    private static readonly PropertyChangedEventArgs HasMoreRepresentativePeopleChanged = new(nameof(HasMoreRepresentativePeople));
    private Guid representativePeopleHouseholdId;
    private int representativePeopleSkip;
    private bool hasMoreRepresentativePeople;
    private Guid? districtFilterId;
    private Guid? categoryFilterId;

    public ObservableCollection<HouseholdOption> DistrictOptions { get; } = [];
    public ObservableCollection<HouseholdOption> CategoryOptions { get; } = [];
    public ObservableCollection<HouseholdOption> RepresentativePeople { get; } = [];
    [Observable] public partial HouseholdOption? SelectedDistrictFilter { get; private set; }
    [Observable] public partial HouseholdOption? SelectedCategoryFilter { get; private set; }
    [Observable] public partial HouseholdOption? SelectedHouseholdDistrict { get; private set; }
    [Observable] public partial HouseholdOption? SelectedHouseholdCategory { get; private set; }
    [Observable] public partial HouseholdOption? SelectedRepresentativePerson { get; private set; }
    public bool HasMoreRepresentativePeople => hasMoreRepresentativePeople;

    public void SelectDistrictFilter(HouseholdOption? option)
    {
        districtFilterId = option?.Id;
        SelectedDistrictFilter = option;
    }

    public void SelectCategoryFilter(HouseholdOption? option)
    {
        categoryFilterId = option?.Id;
        SelectedCategoryFilter = option;
    }

    public bool SelectHouseholdDistrict(HouseholdOption? option)
    {
        if (!CanSelectLookup(option, _districtId)) return false;
        SelectedHouseholdDistrict = option;
        _districtId = option?.Id;
        return true;
    }

    public bool SelectHouseholdCategory(HouseholdOption? option)
    {
        if (!CanSelectLookup(option, _categoryId)) return false;
        SelectedHouseholdCategory = option;
        _categoryId = option?.Id;
        return true;
    }

    public bool SelectRepresentativePerson(HouseholdOption? option)
    {
        if (option is not null && !RepresentativePeople.Any(value => value.Id == option.Id)) return false;
        SelectedRepresentativePerson = option;
        _representativePersonId = option?.Id;
        return true;
    }

    public void ClearHouseholdDistrict() => SelectHouseholdDistrict(null);
    public void ClearHouseholdCategory() => SelectHouseholdCategory(null);
    public void ClearRepresentativePerson() => SelectRepresentativePerson(null);

    [Command(CanExecute = nameof(CanUseCommands))]
    private Task RefreshHouseholdOptionsAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        var lease = _session.Capture(Permission.Read);
        await ReadHouseholdOptionsAsync(lease, token);
        await ReadRepresentativePeopleAsync(lease, replace: true, token);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanLoadMoreRepresentativePeople))]
    private Task LoadMoreRepresentativePeopleAsync(CancellationToken cancellationToken) => RunAsync(async token =>
    {
        var lease = _session.Capture(Permission.Read);
        await ReadRepresentativePeopleAsync(lease, replace: false, token);
    }, cancellationToken);

    private bool CanLoadMoreRepresentativePeople => CanUseCommands && hasMoreRepresentativePeople && representativePeopleHouseholdId == SelectedHousehold?.Id;

    private async Task ReadHouseholdOptionsAsync(SessionLease lease, CancellationToken token)
    {
        var settings = await _application.SendAsync(new GetDirectorySettings(), token);
        token.ThrowIfCancellationRequested();
        _session.EnsureCurrent(lease);
        if (_viewOwnerId != Guid.Empty && _viewOwnerId != lease.User.UserId) return;
        Replace(DistrictOptions, settings.Lookups.Where(value => value.Kind == LookupKind.District).OrderBy(value => value.SortOrder).ThenBy(value => value.LabelRaw, StringComparer.Ordinal)
            .Select(value => new HouseholdOption(value.Id, LookupDisplayName(value), value.IsActive)));
        Replace(CategoryOptions, settings.Lookups.Where(value => value.Kind == LookupKind.HouseholdCategory).OrderBy(value => value.SortOrder).ThenBy(value => value.LabelRaw, StringComparer.Ordinal)
            .Select(value => new HouseholdOption(value.Id, LookupDisplayName(value), value.IsActive)));
        SelectedDistrictFilter = FindOption(DistrictOptions, districtFilterId);
        SelectedCategoryFilter = FindOption(CategoryOptions, categoryFilterId);
        SelectedHouseholdDistrict = FindOption(DistrictOptions, _districtId);
        SelectedHouseholdCategory = FindOption(CategoryOptions, _categoryId);
    }

    private async Task ReadRepresentativePeopleAsync(SessionLease lease, bool replace, CancellationToken token)
    {
        var householdId = SelectedHousehold?.Id ?? Guid.Empty;
        if (householdId == Guid.Empty)
        {
            if (replace) ClearRepresentativePeople();
            return;
        }
        var skip = replace || representativePeopleHouseholdId != householdId ? 0 : representativePeopleSkip;
        var people = await _application.SendAsync(new GetPeople(HouseholdId: householdId, Skip: skip, Take: 100), token);
        var representative = replace && _representativePersonId is { } representativeId
            ? await _application.SendAsync(new GetPerson(representativeId), token) : null;
        token.ThrowIfCancellationRequested();
        _session.EnsureCurrent(lease);
        if (SelectedHousehold?.Id != householdId || _draftId != householdId || _draftOwnerId != lease.User.UserId) return;
        if (replace || representativePeopleHouseholdId != householdId) RepresentativePeople.Clear();
        foreach (var person in people)
            if (!RepresentativePeople.Any(value => value.Id == person.Id)) RepresentativePeople.Add(PersonOption(person));
        if (representative is { IsDeleted: false } current && !RepresentativePeople.Any(value => value.Id == current.Id))
            RepresentativePeople.Add(PersonOption(current));
        representativePeopleHouseholdId = householdId;
        representativePeopleSkip = checked(skip + people.Count);
        hasMoreRepresentativePeople = people.Count == 100;
        OnPropertyChanged(HasMoreRepresentativePeopleChanged);
        SelectedRepresentativePerson = FindOption(RepresentativePeople, _representativePersonId);
        LoadMoreRepresentativePeopleCommand.NotifyCanExecuteChanged();
    }

    private void LoadHouseholdDraftOptions()
    {
        SelectedHouseholdDistrict = FindOption(DistrictOptions, _districtId);
        SelectedHouseholdCategory = FindOption(CategoryOptions, _categoryId);
        ClearRepresentativePeople();
    }

    private void ClearHouseholdOptionsForLock()
    {
        DistrictOptions.Clear(); CategoryOptions.Clear(); RepresentativePeople.Clear();
        SelectedDistrictFilter = null; SelectedCategoryFilter = null;
        SelectedHouseholdDistrict = null; SelectedHouseholdCategory = null; SelectedRepresentativePerson = null;
        representativePeopleHouseholdId = Guid.Empty; representativePeopleSkip = 0;
        hasMoreRepresentativePeople = false;
        OnPropertyChanged(HasMoreRepresentativePeopleChanged);
        LoadMoreRepresentativePeopleCommand.NotifyCanExecuteChanged();
    }

    private void ClearRepresentativePeople()
    {
        RepresentativePeople.Clear();
        SelectedRepresentativePerson = null;
        representativePeopleHouseholdId = Guid.Empty; representativePeopleSkip = 0;
        hasMoreRepresentativePeople = false;
        OnPropertyChanged(HasMoreRepresentativePeopleChanged);
        LoadMoreRepresentativePeopleCommand.NotifyCanExecuteChanged();
    }

    private static bool CanSelectLookup(HouseholdOption? option, Guid? currentId) => option is null || option.IsActive || option.Id == currentId;
    private static HouseholdOption? FindOption(IEnumerable<HouseholdOption> options, Guid? id) => id is { } value ? options.FirstOrDefault(option => option.Id == value) : null;
    private static HouseholdOption PersonOption(PersonDetails value) => new(value.Id, string.IsNullOrWhiteSpace(value.Input.ReadingRaw) ? value.Input.NameRaw : $"{value.Input.NameRaw}（{value.Input.ReadingRaw}）", true);
    private static string LookupDisplayName(LookupOption value) => value.IsActive ? value.LabelRaw : $"{value.LabelRaw}（無効）";

    private static void Replace<T>(ObservableCollection<T> destination, IEnumerable<T> values)
    {
        destination.Clear();
        foreach (var value in values) destination.Add(value);
    }
}
