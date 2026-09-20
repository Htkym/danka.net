using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Zen.Mvvm;

namespace Danka.NET.Presentation.People;

[ViewModel]
public sealed partial class PeopleEditor : WorkspaceEditor
{
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanEditDraftChanged = new(nameof(CanEditDraft));
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanRemoveChanged = new(nameof(CanRemove));
    private static readonly System.ComponentModel.PropertyChangedEventArgs HasDraftChanged = new(nameof(HasDraft));
    private static readonly System.ComponentModel.PropertyChangedEventArgs IsAdministratorChanged = new(nameof(IsAdministrator));
    private Guid draftId;
    private long draftRevision;
    private PersonInput? baselineInput;
    private IReadOnlyList<SearchAliasInput> baselineAliases = [];
    private IReadOnlyList<HouseholdRelationInput> baselineHouseholds = [];
    private SavePerson? pendingSave;
    private SetPersonDeleted? pendingDeletion;
    private bool saveRequiresConfirmation;
    private bool deletionRequiresConfirmation;
    private readonly Dictionary<Guid, string> householdNames = [];

    public PeopleEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction)
        : base(application, session, dispatcher, interaction)
    {
        People = [];
        HouseholdOptions = [];
        Aliases = [];
        HouseholdLinks = [];
        HouseholdLinkRows = [];
        BirthDate = new();
        Aliases.CollectionChanged += DraftChanged;
        HouseholdLinks.CollectionChanged += (_, e) => { DraftChanged(null, e); RefreshHouseholdLinkRows(); };
        HouseholdOptions.CollectionChanged += (_, _) => RememberHouseholdNames();
        BirthDate.PropertyChanged += (_, _) => OnPropertyChanged(HasDraftChanged);
        ClearDraft();
    }

    public override string Title => "人物";
    public ObservableCollection<PersonDetails> People { get; }
    public ObservableCollection<HouseholdDetails> HouseholdOptions { get; }
    public ObservableCollection<SearchAliasInput> Aliases { get; }
    public ObservableCollection<HouseholdRelationInput> HouseholdLinks { get; }
    public ObservableCollection<HouseholdLinkDisplay> HouseholdLinkRows { get; }
    public HistoricalDateEditor BirthDate { get; }

    [Observable] public partial string SearchText { get; set; }
    [Observable] public partial string HouseholdSearchText { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Name { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Reading { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string PostalCode { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Address { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Phone { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Note { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Reason { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial AliasKind AliasKind { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string AliasText { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string AliasReading { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Relationship { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string RelationshipNote { get; set; }
    [Observable] public partial bool IsTrashVisible { get; private set; }
    [Observable] public partial bool IsApplyingPeople { get; private set; }
    [Observable, Notify(nameof(CanEditDraft))] public partial bool IsEditing { get; private set; }
    [Observable] public partial PersonDetails? SelectedPerson { get; private set; }
    [Observable] public partial SearchAliasInput? SelectedAlias { get; private set; }
    [Observable] public partial HouseholdRelationInput? SelectedHouseholdLink { get; private set; }
    [Observable] public partial HouseholdDetails? SelectedHouseholdOption { get; set; }

    public bool IsAdministrator => Session.Current is { Role: UserRole.Administrator };
    public bool CanRemove => CanWrite && IsAdministrator;
    public bool CanEditDraft => CanWrite && IsEditing;
    public override bool HasDraft => IsEditing && (!Equals(BuildInput(), baselineInput)
        || !Aliases.SequenceEqual(baselineAliases) || !HouseholdLinks.SequenceEqual(baselineHouseholds) || BirthDate.HasChanges
        || !string.IsNullOrEmpty(Reason) || HasAliasStaging() || HasHouseholdLinkStaging());

    protected override async Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (IsTrashVisible) Session.EnsureCurrent(Session.Capture(Permission.DeleteOrRestore));
        var people = await Application.SendAsync(new GetPeople(SearchText, Deleted: IsTrashVisible, Take: 100), cancellationToken);
        Apply(lease, () =>
        {
            ReplacePeople(people);
            StatusText = $"{people.Count} 件を表示しています。";
        });
    }

    protected override async Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        CommitStaging();
        var request = GetSaveRequest(BuildInput(), Aliases.ToArray(), HouseholdLinks.ToArray());
        var retry = saveRequiresConfirmation;
        saveRequiresConfirmation = true;
        LedgerSaveResult result;
        try { result = await Application.SendAsync(request, cancellationToken); }
        catch (UseCaseException) when (!retry) { ClearFailedSave(request); throw; }
        var exact = await Application.SendAsync(new GetPerson(result.Id), cancellationToken)
            ?? throw new UseCaseException("RECORD_NOT_FOUND", "保存した人物を読み直せませんでした。もう一度更新してください。");
        var people = await Application.SendAsync(new GetPeople(SearchText, Deleted: IsTrashVisible, Take: 100), cancellationToken);
        var households = await ReadRelatedHouseholdsAsync(exact, cancellationToken);
        Apply(lease, () =>
        {
            ReplaceHouseholdOptions(households);
            LoadDraft(exact);
            ReplacePeople(people);
            pendingSave = null;
            saveRequiresConfirmation = false;
            StatusText = "人物を保存しました。";
        });
    }

    protected override void ClearDraft()
    {
        draftId = Guid.Empty;
        draftRevision = 0;
        baselineInput = null;
        baselineAliases = [];
        baselineHouseholds = [];
        pendingSave = null;
        pendingDeletion = null;
        saveRequiresConfirmation = false;
        deletionRequiresConfirmation = false;
        SearchText = HouseholdSearchText = Name = Reading = PostalCode = Address = Phone = Note = Reason = AliasText = AliasReading = Relationship = RelationshipNote = string.Empty;
        AliasKind = AliasKind.SearchAlias;
        BirthDate.Load(null);
        Aliases.Clear();
        HouseholdLinks.Clear();
        SelectedPerson = null;
        SelectedAlias = null;
        SelectedHouseholdLink = null;
        SelectedHouseholdOption = null;
        IsTrashVisible = false;
        IsEditing = false;
        OnPropertyChanged(HasDraftChanged);
    }

    protected override void ClearPrivateLists()
    {
        IsApplyingPeople = true;
        try { People.Clear(); HouseholdOptions.Clear(); HouseholdLinkRows.Clear(); householdNames.Clear(); }
        finally { IsApplyingPeople = false; }
    }

    public async Task<bool> SelectPersonAsync(PersonDetails? person, CancellationToken cancellationToken = default)
    {
        if (person == SelectedPerson) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, async (lease, token) =>
        {
            var households = person is null ? Array.Empty<HouseholdDetails>() : await ReadRelatedHouseholdsAsync(person, token);
            Apply(lease, () => ReplaceHouseholdOptions(households));
            Apply(lease, () => LoadDraft(person));
        }, cancellationToken);
        return true;
    }

    [Command(CanExecute = nameof(CanWrite))]
    private async Task NewPersonAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(WritePermission, (lease, token) =>
        {
            Apply(lease, () => { ClearDraft(); draftId = Guid.NewGuid(); IsEditing = true; StatusText = "新しい人物を入力してください。"; });
            return Task.CompletedTask;
        }, cancellationToken);
    }

    [Command(CanExecute = nameof(CanRead))]
    private async Task CancelEditAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(Permission.Read, (lease, token) =>
        {
            Apply(lease, () => { ClearDraft(); StatusText = "入力を取り消しました。"; });
            return Task.CompletedTask;
        }, cancellationToken);
    }

    [Command(CanExecute = nameof(CanRead))]
    private Task SearchHouseholdsAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var households = await Application.SendAsync(new GetHouseholds(HouseholdSearchText, Take: 100), token);
        Apply(lease, () =>
        {
            ReplaceHouseholdOptions(households);
        });
    }, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private Task AddOrUpdateAliasAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, token) =>
    {
        Apply(lease, () =>
        {
            var value = new SearchAliasInput(SelectedAlias?.Id ?? Guid.NewGuid(), AliasKind, AliasText, NullIfEmpty(AliasReading));
            if (SelectedAlias is { } selected) Aliases[Aliases.IndexOf(selected)] = value; else Aliases.Add(value);
            SelectedAlias = null; AliasText = AliasReading = string.Empty; AliasKind = AliasKind.SearchAlias;
        });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private Task AddOrUpdateHouseholdLinkAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, token) =>
    {
        Apply(lease, () =>
        {
            var household = SelectedHouseholdOption ?? throw new UseCaseException("REFERENCE_INVALID", "世帯を選択してください。");
            var value = new HouseholdRelationInput(SelectedHouseholdLink?.Id ?? Guid.NewGuid(), household.Id, NullIfEmpty(Relationship), NullIfEmpty(RelationshipNote));
            if (SelectedHouseholdLink is { } selected) HouseholdLinks[HouseholdLinks.IndexOf(selected)] = value; else HouseholdLinks.Add(value);
            SelectedHouseholdLink = null; SelectedHouseholdOption = null; Relationship = RelationshipNote = string.Empty;
        });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRemove))]
    private Task RemoveAliasAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, (lease, token) =>
    {
        Apply(lease, () => { if (SelectedAlias is { } value) Aliases.Remove(value); SelectedAlias = null; });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRemove))]
    private Task RemoveHouseholdLinkAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, (lease, token) =>
    {
        Apply(lease, () => { if (SelectedHouseholdLink is { } value) HouseholdLinks.Remove(value); SelectedHouseholdLink = null; });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task ToggleTrashAsync(CancellationToken cancellationToken) => RunAsync(IsTrashVisible ? Permission.DeleteOrRestore : Permission.Read, async (lease, token) =>
    {
        var next = !IsTrashVisible;
        if (next) Session.EnsureCurrent(Session.Capture(Permission.DeleteOrRestore));
        var people = await Application.SendAsync(new GetPeople(SearchText, Deleted: next, Take: 100), token);
        Apply(lease, () => { IsTrashVisible = next; ReplacePeople(people); });
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRemove))]
    private Task SetPersonDeletedAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, async (lease, token) =>
    {
        var person = SelectedPerson ?? throw new UseCaseException("VALIDATION_FAILED", "対象の人物を選択してください。");
        var request = GetDeleteRequest(person);
        var retry = deletionRequiresConfirmation;
        deletionRequiresConfirmation = true;
        try { await Application.SendAsync(request, token); }
        catch (UseCaseException) when (!retry) { ClearFailedDeletion(request); throw; }
        var people = await Application.SendAsync(new GetPeople(SearchText, Deleted: false, Take: 100), token);
        Apply(lease, () =>
        {
            ReplacePeople(people);
            pendingDeletion = null;
            deletionRequiresConfirmation = false;
            ClearDraft();
            StatusText = request.Deleted ? "人物を削除しました。" : "人物を復元しました。";
        });
    }, cancellationToken);

    public void SelectAlias(SearchAliasInput? value)
    {
        SelectedAlias = value;
        if (value is null) return;
        AliasKind = value.Kind; AliasText = value.TextRaw; AliasReading = value.ReadingRaw ?? string.Empty;
    }

    public void SelectHouseholdLink(HouseholdRelationInput? value)
    {
        SelectedHouseholdLink = value;
        if (value is null) return;
        SelectedHouseholdOption = HouseholdOptions.FirstOrDefault(x => x.Id == value.HouseholdId);
        Relationship = value.RelationshipRaw ?? string.Empty; RelationshipNote = value.NoteRaw ?? string.Empty;
    }

    private void LoadDraft(PersonDetails? value)
    {
        IsEditing = value is not null;
        SelectedPerson = value;
        draftId = value?.Id ?? Guid.Empty;
        draftRevision = value?.Revision ?? 0;
        var input = value?.Input;
        Name = input?.NameRaw ?? string.Empty; Reading = input?.ReadingRaw ?? string.Empty;
        PostalCode = input?.PostalCodeRaw ?? string.Empty; Address = input?.AddressRaw ?? string.Empty;
        Phone = input?.PhoneRaw ?? string.Empty; Note = input?.NoteRaw ?? string.Empty; Reason = string.Empty;
        BirthDate.Load(input?.BirthDate);
        Aliases.Clear(); foreach (var alias in value?.Aliases ?? []) Aliases.Add(alias);
        HouseholdLinks.Clear(); foreach (var link in value?.Households ?? []) HouseholdLinks.Add(link);
        baselineInput = BuildInput(); baselineAliases = Aliases.ToArray(); baselineHouseholds = HouseholdLinks.ToArray();
        SelectedAlias = null; SelectedHouseholdLink = null; SelectedHouseholdOption = null; AliasText = AliasReading = Relationship = RelationshipNote = string.Empty;
        OnPropertyChanged(HasDraftChanged);
    }

    private PersonInput BuildInput() => new(Name, NullIfEmpty(Reading), NullIfEmpty(PostalCode), NullIfEmpty(Address), NullIfEmpty(Phone), BirthDate.Build(), NullIfEmpty(Note));

    private void ReplacePeople(IReadOnlyList<PersonDetails> values)
    {
        IsApplyingPeople = true;
        try { People.Clear(); foreach (var person in values) People.Add(person); }
        finally { IsApplyingPeople = false; }
    }

    private SavePerson GetSaveRequest(PersonInput input, IReadOnlyList<SearchAliasInput> aliases, IReadOnlyList<HouseholdRelationInput> households)
    {
        if (pendingSave is { } request && request.PersonId == draftId && request.ExpectedRevision == draftRevision && request.Input == input
            && request.Reason == NullIfEmpty(Reason) && request.Aliases.SequenceEqual(aliases) && request.Households.SequenceEqual(households)) return request;
        if (saveRequiresConfirmation) throw new UseCaseException("SAVE_CONFIRMATION_REQUIRED", "前の保存結果を確認中です。入力を変更する前に、一覧を更新して保存結果を確認してください。");
        return pendingSave = new SavePerson(Guid.NewGuid(), draftId, draftRevision, input, NullIfEmpty(Reason))
        {
            Aliases = aliases, Households = households
        };
    }

    private SetPersonDeleted GetDeleteRequest(PersonDetails person)
    {
        if (pendingDeletion is { } request && request.PersonId == person.Id && request.ExpectedRevision == person.Revision
            && request.Deleted == !person.IsDeleted && request.Reason == Reason) return request;
        if (deletionRequiresConfirmation) throw new UseCaseException("DELETE_CONFIRMATION_REQUIRED", "前の削除・復元結果を確認中です。一覧を更新してから操作してください。");
        return pendingDeletion = new SetPersonDeleted(Guid.NewGuid(), person.Id, person.Revision, !person.IsDeleted, Reason);
    }

    private void ClearFailedSave(SavePerson request)
    {
        if (pendingSave != request) return;
        pendingSave = null;
        saveRequiresConfirmation = false;
    }

    private void ClearFailedDeletion(SetPersonDeleted request)
    {
        if (pendingDeletion != request) return;
        pendingDeletion = null;
        deletionRequiresConfirmation = false;
    }

    private bool HasAliasStaging() => SelectedAlias is { } selected
        ? AliasKind != selected.Kind || AliasText != selected.TextRaw || AliasReading != (selected.ReadingRaw ?? string.Empty)
        : AliasKind != AliasKind.SearchAlias || AliasText.Length != 0 || AliasReading.Length != 0;

    private bool HasHouseholdLinkStaging()
    {
        if (SelectedHouseholdLink is { } selected)
            return (SelectedHouseholdOption?.Id ?? selected.HouseholdId) != selected.HouseholdId
                || Relationship != (selected.RelationshipRaw ?? string.Empty) || RelationshipNote != (selected.NoteRaw ?? string.Empty);
        return SelectedHouseholdOption is not null || Relationship.Length != 0 || RelationshipNote.Length != 0;
    }

    private void CommitStaging()
    {
        if (HasAliasStaging())
        {
            if (AliasText.Length == 0) throw new UseCaseException("VALIDATION_FAILED", "別名の原文を入力するか、入力を取り消してください。");
            var value = new SearchAliasInput(SelectedAlias?.Id ?? Guid.NewGuid(), AliasKind, AliasText, NullIfEmpty(AliasReading));
            if (SelectedAlias is { } selected) Aliases[Aliases.IndexOf(selected)] = value; else Aliases.Add(value);
            SelectedAlias = null; AliasText = AliasReading = string.Empty; AliasKind = AliasKind.SearchAlias;
        }
        if (HasHouseholdLinkStaging())
        {
            var id = SelectedHouseholdOption?.Id ?? SelectedHouseholdLink?.HouseholdId
                ?? throw new UseCaseException("REFERENCE_INVALID", "世帯を選択してください。");
            var value = new HouseholdRelationInput(SelectedHouseholdLink?.Id ?? Guid.NewGuid(), id, NullIfEmpty(Relationship), NullIfEmpty(RelationshipNote));
            if (SelectedHouseholdLink is { } selected) HouseholdLinks[HouseholdLinks.IndexOf(selected)] = value; else HouseholdLinks.Add(value);
            SelectedHouseholdLink = null; SelectedHouseholdOption = null; Relationship = RelationshipNote = string.Empty;
        }
    }

    private void ReplaceHouseholdOptions(IReadOnlyList<HouseholdDetails> values)
    {
        HouseholdOptions.Clear();
        foreach (var household in values) HouseholdOptions.Add(household);
    }

    private async Task<IReadOnlyList<HouseholdDetails>> ReadRelatedHouseholdsAsync(PersonDetails person, CancellationToken token)
    {
        var results = new List<HouseholdDetails>();
        foreach (var id in person.Households.Select(link => link.HouseholdId).Distinct())
            if (await Application.SendAsync(new GetHousehold(id), token) is { } household) results.Add(household);
        return results;
    }

    private void RememberHouseholdNames()
    {
        foreach (var household in HouseholdOptions) householdNames[household.Id] = household.Input.DisplayNameRaw;
        RefreshHouseholdLinkRows();
    }

    private void RefreshHouseholdLinkRows()
    {
        HouseholdLinkRows.Clear();
        var number = 0;
        foreach (var link in HouseholdLinks)
        {
            number++;
            HouseholdLinkRows.Add(new(link, householdNames.GetValueOrDefault(link.HouseholdId, "世帯名を読み込めていません"), number));
        }
    }

    private void DraftChanged(object? sender, NotifyCollectionChangedEventArgs e) => OnPropertyChanged(HasDraftChanged);
    private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;

    protected override void NotifyCommands()
    {
        base.NotifyCommands();
        OnPropertyChanged(IsAdministratorChanged);
        OnPropertyChanged(CanRemoveChanged);
        OnPropertyChanged(CanEditDraftChanged);
        NewPersonCommand.NotifyCanExecuteChanged();
        CancelEditCommand.NotifyCanExecuteChanged();
        SearchHouseholdsCommand.NotifyCanExecuteChanged();
        AddOrUpdateAliasCommand.NotifyCanExecuteChanged();
        AddOrUpdateHouseholdLinkCommand.NotifyCanExecuteChanged();
        RemoveAliasCommand.NotifyCanExecuteChanged();
        RemoveHouseholdLinkCommand.NotifyCanExecuteChanged();
        ToggleTrashCommand.NotifyCanExecuteChanged();
        SetPersonDeletedCommand.NotifyCanExecuteChanged();
    }
}
