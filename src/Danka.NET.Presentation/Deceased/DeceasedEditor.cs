using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Deceased;

[ViewModel]
public sealed partial class DeceasedEditor : WorkspaceEditor
{
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanEditDraftChanged;
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanRemoveChanged;
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanSelectPersonChanged;
    private static readonly System.ComponentModel.PropertyChangedEventArgs HasDraftChanged;
    private static readonly System.ComponentModel.PropertyChangedEventArgs IsAdministratorChanged;
    private static readonly System.ComponentModel.PropertyChangedEventArgs SelectedHouseholdOptionChanged;
    private static readonly System.ComponentModel.PropertyChangedEventArgs SelectedPersonChanged;
    private static readonly System.ComponentModel.PropertyChangedEventArgs SelectedRelatedPersonOptionChanged;
    private Guid draftId;
    private long draftRevision;
    private DeceasedInput? baselineInput;
    private IReadOnlyList<HouseholdRelationInput> baselineHouseholds;
    private IReadOnlyList<RelatedPersonInput> baselineRelatedPeople;
    private SaveDeceased? pendingSave;
    private SetDeceasedDeleted? pendingDeletion;
    private bool saveRequiresConfirmation;
    private bool deletionRequiresConfirmation;
    private bool isReplacingReferenceOptions;
    private readonly Dictionary<Guid, string> householdNames;
    private readonly Dictionary<Guid, string> personNames;

    static DeceasedEditor()
    {
        CanEditDraftChanged = new(nameof(CanEditDraft));
        CanRemoveChanged = new(nameof(CanRemove));
        CanSelectPersonChanged = new(nameof(CanSelectPerson));
        HasDraftChanged = new(nameof(HasDraft));
        IsAdministratorChanged = new(nameof(IsAdministrator));
        SelectedHouseholdOptionChanged = new(nameof(SelectedHouseholdOption));
        SelectedPersonChanged = new(nameof(SelectedPerson));
        SelectedRelatedPersonOptionChanged = new(nameof(SelectedRelatedPersonOption));
    }

    public DeceasedEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction)
        : base(application, session, dispatcher, interaction)
    {
        DeceasedRecords = [];
        PersonOptions = [];
        HouseholdOptions = [];
        RelatedPersonOptions = [];
        HouseholdLinks = [];
        RelatedPeople = [];
        HouseholdLinkRows = [];
        RelatedPersonRows = [];
        householdNames = [];
        personNames = [];
        DeathDate = new HistoricalDateEditor();
        HouseholdLinks.CollectionChanged += OnRelationsChanged;
        RelatedPeople.CollectionChanged += OnRelationsChanged;
        HouseholdOptions.CollectionChanged += OnHouseholdOptionsChanged;
        PersonOptions.CollectionChanged += OnPersonOptionsChanged;
        RelatedPersonOptions.CollectionChanged += OnPersonOptionsChanged;
        DeathDate.PropertyChanged += OnDeathDateChanged;
        baselineHouseholds = [];
        baselineRelatedPeople = [];
        ClearDraft();
    }

    public override string Title => "過去帳";
    public ObservableCollection<DeceasedDetails> DeceasedRecords { get; }
    public ObservableCollection<PersonDetails> PersonOptions { get; }
    public ObservableCollection<HouseholdDetails> HouseholdOptions { get; }
    public ObservableCollection<PersonDetails> RelatedPersonOptions { get; }
    public ObservableCollection<HouseholdRelationInput> HouseholdLinks { get; }
    public ObservableCollection<RelatedPersonInput> RelatedPeople { get; }
    public ObservableCollection<DeceasedHouseholdLinkDisplay> HouseholdLinkRows { get; }
    public ObservableCollection<DeceasedPersonLinkDisplay> RelatedPersonRows { get; }
    public HistoricalDateEditor DeathDate { get; }

    [Observable] public partial string SearchText { get; set; }
    [Observable] public partial string PersonSearchText { get; set; }
    [Observable] public partial string HouseholdSearchText { get; set; }
    [Observable] public partial string RelatedPersonSearchText { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string SecularName { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string SecularReading { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string DharmaName { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string DharmaReading { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string RecordedAgeLabel { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string RecordedAgeText { get; set; }
    [Observable] public partial string ReferenceFullAgeText { get; private set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Note { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string Reason { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string HouseholdRelationship { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string HouseholdRelationshipNote { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string RelatedPersonRelationship { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string RelatedPersonRole { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string RelatedPersonNote { get; set; }
    [Observable] public partial bool IsTrashVisible { get; private set; }
    [Observable] public partial bool IsApplyingRecords { get; private set; }
    [Observable, Notify(nameof(CanEditDraft))] public partial bool IsEditing { get; private set; }
    [Observable, Notify(nameof(CanEditDraft)), Notify(nameof(CanSelectPerson))] public partial DeceasedDetails? SelectedDeceased { get; private set; }
    [Observable, Notify(nameof(HasDraft))] public partial PersonDetails? SelectedPerson { get; set; }
    [Observable] public partial HouseholdRelationInput? SelectedHouseholdLink { get; private set; }
    [Observable, Notify(nameof(HasDraft))] public partial HouseholdDetails? SelectedHouseholdOption { get; set; }
    [Observable] public partial RelatedPersonInput? SelectedRelatedPersonLink { get; private set; }
    [Observable, Notify(nameof(HasDraft))] public partial PersonDetails? SelectedRelatedPersonOption { get; set; }

    public bool IsAdministrator => Session.Current is { Role: UserRole.Administrator };
    public bool CanRemove => CanWrite && IsAdministrator;
    public bool CanEditDraft => CanWrite && IsEditing && SelectedDeceased?.IsDeleted != true;
    public bool CanSelectPerson => CanEditDraft && SelectedDeceased is null;
    public bool IsReplacingReferenceOptions => isReplacingReferenceOptions;
    public override bool HasDraft => IsEditing && (baselineInput is null || !Equals(TryBuildInput(), baselineInput)
        || !HouseholdLinks.SequenceEqual(baselineHouseholds) || !RelatedPeople.SequenceEqual(baselineRelatedPeople)
        || DeathDate.HasChanges || !string.IsNullOrEmpty(Reason) || HasHouseholdLinkStaging() || HasRelatedPersonStaging());

    protected override async Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (IsTrashVisible) Session.EnsureCurrent(Session.Capture(Permission.DeleteOrRestore));
        var records = await Application.SendAsync(new GetDeceasedRecords(SearchText, Deleted: IsTrashVisible, Take: 100), cancellationToken);
        Apply(lease, () =>
        {
            ReplaceRecords(records);
            StatusText = $"{records.Count} 件を表示しています。";
        });
    }

    protected override async Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (SelectedDeceased?.IsDeleted == true) throw new UseCaseException("DECEASED_DELETED", "ごみ箱の過去帳は復元してから編集してください。");
        CommitStaging();
        var request = GetSaveRequest(BuildInput(), HouseholdLinks.ToArray(), RelatedPeople.ToArray());
        var retry = saveRequiresConfirmation;
        saveRequiresConfirmation = true;
        LedgerSaveResult result;
        try { result = await Application.SendAsync(request, cancellationToken); }
        catch (UseCaseException) when (!retry) { ClearFailedSave(request); throw; }

        var exact = await Application.SendAsync(new GetDeceased(result.Id), cancellationToken)
            ?? throw new UseCaseException("RECORD_NOT_FOUND", "保存した過去帳を読み直せませんでした。もう一度更新してください。");
        var records = await Application.SendAsync(new GetDeceasedRecords(SearchText, Deleted: IsTrashVisible, Take: 100), cancellationToken);
        var related = await ReadRelatedReferencesAsync(exact, cancellationToken);
        Apply(lease, () =>
        {
            ApplyRelatedReferences(exact, related.People, related.Households);
            LoadDraft(exact);
            ReplaceRecords(records);
            pendingSave = null;
            saveRequiresConfirmation = false;
            StatusText = "過去帳を保存しました。";
        });
    }

    protected override void ClearDraft()
    {
        draftId = Guid.Empty;
        draftRevision = 0;
        baselineInput = null;
        baselineHouseholds = [];
        baselineRelatedPeople = [];
        pendingSave = null;
        pendingDeletion = null;
        saveRequiresConfirmation = false;
        deletionRequiresConfirmation = false;
        SearchText = PersonSearchText = HouseholdSearchText = RelatedPersonSearchText = SecularName = SecularReading = DharmaName = DharmaReading = RecordedAgeLabel = RecordedAgeText = Note = Reason = HouseholdRelationship = HouseholdRelationshipNote = RelatedPersonRelationship = RelatedPersonRole = RelatedPersonNote = string.Empty;
        DeathDate.Load(null);
        HouseholdLinks.Clear();
        RelatedPeople.Clear();
        SelectedDeceased = null;
        SelectedPerson = null;
        SelectedHouseholdLink = null;
        SelectedHouseholdOption = null;
        SelectedRelatedPersonLink = null;
        SelectedRelatedPersonOption = null;
        IsTrashVisible = false;
        IsEditing = false;
        ReferenceFullAgeText = "参考満年齢: 人物と没年月日を選択すると表示します。";
        OnPropertyChanged(HasDraftChanged);
    }

    protected override void ClearPrivateLists()
    {
        IsApplyingRecords = true;
        try
        {
            DeceasedRecords.Clear();
            ClearReferenceOptions();
            HouseholdLinkRows.Clear();
            RelatedPersonRows.Clear();
            householdNames.Clear();
            personNames.Clear();
        }
        finally { IsApplyingRecords = false; }
    }

    public async Task<bool> SelectDeceasedAsync(DeceasedDetails? deceased, CancellationToken cancellationToken = default)
    {
        if (deceased == SelectedDeceased) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(deceased?.IsDeleted == true ? Permission.DeleteOrRestore : Permission.Read, async (lease, token) =>
        {
            var exact = deceased?.IsDeleted == true ? deceased : deceased is null ? null : await Application.SendAsync(new GetDeceased(deceased.Id), token);
            if (deceased is not null && exact is null) throw new UseCaseException("RECORD_NOT_FOUND", "選択した過去帳を読み込めませんでした。");
            var related = exact is null ? (People: (IReadOnlyList<PersonDetails>)Array.Empty<PersonDetails>(), Households: (IReadOnlyList<HouseholdDetails>)Array.Empty<HouseholdDetails>())
                : await ReadRelatedReferencesAsync(exact, token);
            Apply(lease, () =>
            {
                if (exact is not null) ApplyRelatedReferences(exact, related.People, related.Households);
                LoadDraft(exact);
            });
        }, cancellationToken);
        return true;
    }

    [Command(CanExecute = nameof(CanWrite))]
    private async Task NewDeceasedAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(WritePermission, (lease, _) =>
        {
            Apply(lease, () => { ClearDraft(); draftId = Guid.NewGuid(); IsEditing = true; StatusText = "既存の人物を選択して、過去帳を入力してください。"; });
            return Task.CompletedTask;
        }, cancellationToken);
    }

    [Command(CanExecute = nameof(CanRead))]
    private async Task CancelEditAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(Permission.Read, (lease, _) =>
        {
            Apply(lease, () => { ClearDraft(); StatusText = "入力を取り消しました。"; });
            return Task.CompletedTask;
        }, cancellationToken);
    }

    [Command(CanExecute = nameof(CanRead))]
    private Task SearchPeopleAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var people = await Application.SendAsync(new GetPeople(PersonSearchText, Take: 100), token);
        Apply(lease, () => ReplacePersonOptions(people));
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task SearchHouseholdsAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var households = await Application.SendAsync(new GetHouseholds(HouseholdSearchText, Take: 100), token);
        Apply(lease, () => ReplaceHouseholdOptions(households));
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task SearchRelatedPeopleAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var people = await Application.SendAsync(new GetPeople(RelatedPersonSearchText, Take: 100), token);
        Apply(lease, () => ReplaceRelatedPersonOptions(people.Where(person => person.Id != SelectedPerson?.Id).ToArray()));
    }, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private Task AddOrUpdateHouseholdLinkAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, _) =>
    {
        Apply(lease, () => CommitHouseholdLink(true));
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private Task AddOrUpdateRelatedPersonAsync(CancellationToken cancellationToken) => RunAsync(WritePermission, (lease, _) =>
    {
        Apply(lease, () => CommitRelatedPerson(true));
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRemove))]
    private Task RemoveHouseholdLinkAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, (lease, _) =>
    {
        Apply(lease, () => { if (SelectedHouseholdLink is { } value) HouseholdLinks.Remove(value); SelectedHouseholdLink = null; });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRemove))]
    private Task RemoveRelatedPersonAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, (lease, _) =>
    {
        Apply(lease, () => { if (SelectedRelatedPersonLink is { } value) RelatedPeople.Remove(value); SelectedRelatedPersonLink = null; });
        return Task.CompletedTask;
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task ToggleTrashAsync(CancellationToken cancellationToken) => RunAsync(IsTrashVisible ? Permission.DeleteOrRestore : Permission.Read, async (lease, token) =>
    {
        var next = !IsTrashVisible;
        if (next) Session.EnsureCurrent(Session.Capture(Permission.DeleteOrRestore));
        var records = await Application.SendAsync(new GetDeceasedRecords(SearchText, Deleted: next, Take: 100), token);
        Apply(lease, () => { IsTrashVisible = next; ReplaceRecords(records); });
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRemove))]
    private Task SetDeceasedDeletedAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, async (lease, token) =>
    {
        var deceased = SelectedDeceased ?? throw new UseCaseException("VALIDATION_FAILED", "対象の過去帳を選択してください。");
        var request = GetDeleteRequest(deceased);
        var retry = deletionRequiresConfirmation;
        deletionRequiresConfirmation = true;
        try { await Application.SendAsync(request, token); }
        catch (UseCaseException) when (!retry) { ClearFailedDeletion(request); throw; }
        var records = await Application.SendAsync(new GetDeceasedRecords(SearchText, Deleted: IsTrashVisible, Take: 100), token);
        Apply(lease, () =>
        {
            ReplaceRecords(records);
            pendingDeletion = null;
            deletionRequiresConfirmation = false;
            var trashVisible = IsTrashVisible;
            var searchText = SearchText;
            ClearDraft();
            IsTrashVisible = trashVisible;
            SearchText = searchText;
            StatusText = request.Deleted ? "過去帳を削除しました。" : "過去帳を復元しました。";
        });
    }, cancellationToken);

    public void SelectHouseholdLink(HouseholdRelationInput? value)
    {
        SelectedHouseholdLink = value;
        if (value is null) return;
        SelectedHouseholdOption = HouseholdOptions.FirstOrDefault(item => item.Id == value.HouseholdId);
        HouseholdRelationship = value.RelationshipRaw ?? string.Empty;
        HouseholdRelationshipNote = value.NoteRaw ?? string.Empty;
    }

    public void SelectPerson(PersonDetails? value)
    {
        SelectedPerson = value;
        RefreshReferenceFullAge();
    }

    public void SelectHouseholdOption(HouseholdDetails? value) => SelectedHouseholdOption = value;

    public void SelectRelatedPersonOption(PersonDetails? value) => SelectedRelatedPersonOption = value;

    public void SelectRelatedPerson(RelatedPersonInput? value)
    {
        SelectedRelatedPersonLink = value;
        if (value is null) return;
        SelectedRelatedPersonOption = RelatedPersonOptions.FirstOrDefault(item => item.Id == value.RelatedPersonId);
        RelatedPersonRelationship = value.RelationshipRaw ?? string.Empty;
        RelatedPersonRole = value.RoleLabelRaw ?? string.Empty;
        RelatedPersonNote = value.NoteRaw ?? string.Empty;
    }

    private void LoadDraft(DeceasedDetails? value)
    {
        IsEditing = value is not null;
        SelectedDeceased = value;
        draftId = value?.Id ?? Guid.Empty;
        draftRevision = value?.Revision ?? 0;
        var input = value?.Input;
        SecularName = input?.SecularNameRaw ?? string.Empty;
        SecularReading = input?.SecularReadingRaw ?? string.Empty;
        DharmaName = input?.DharmaNameRaw ?? string.Empty;
        DharmaReading = input?.DharmaReadingRaw ?? string.Empty;
        RecordedAgeLabel = input?.RecordedAgeLabel ?? string.Empty;
        RecordedAgeText = input?.RecordedAgeText ?? string.Empty;
        Note = input?.NoteRaw ?? string.Empty;
        Reason = string.Empty;
        DeathDate.Load(input?.DeathDate);
        SelectedPerson = input is null ? null : PersonOptions.FirstOrDefault(item => item.Id == input.PersonId);
        HouseholdLinks.Clear(); foreach (var link in value?.Households ?? []) HouseholdLinks.Add(link);
        RelatedPeople.Clear(); foreach (var link in value?.RelatedPeople ?? []) RelatedPeople.Add(link);
        baselineInput = TryBuildInput();
        baselineHouseholds = HouseholdLinks.ToArray();
        baselineRelatedPeople = RelatedPeople.ToArray();
        SelectedHouseholdLink = null;
        SelectedHouseholdOption = null;
        SelectedRelatedPersonLink = null;
        SelectedRelatedPersonOption = null;
        HouseholdRelationship = HouseholdRelationshipNote = RelatedPersonRelationship = RelatedPersonRole = RelatedPersonNote = string.Empty;
        RefreshReferenceFullAge();
        OnPropertyChanged(HasDraftChanged);
    }

    private DeceasedInput BuildInput() => TryBuildInput()
        ?? throw new UseCaseException("VALIDATION_FAILED", "既存の人物と没年月日を入力してください。");

    private DeceasedInput? TryBuildInput()
    {
        var date = DeathDate.Build();
        if (SelectedPerson is null || date is null) return null;
        return new DeceasedInput(SelectedPerson.Id, SecularName, date, NullIfEmpty(SecularReading), NullIfEmpty(RecordedAgeLabel),
            NullIfEmpty(RecordedAgeText), NullIfEmpty(Note), NullIfEmpty(DharmaName), NullIfEmpty(DharmaReading));
    }

    private SaveDeceased GetSaveRequest(DeceasedInput input, IReadOnlyList<HouseholdRelationInput> households, IReadOnlyList<RelatedPersonInput> relatedPeople)
    {
        if (pendingSave is { } request && request.DeceasedId == draftId && request.ExpectedRevision == draftRevision && request.Input == input
            && request.Reason == NullIfEmpty(Reason) && request.Households.SequenceEqual(households) && request.RelatedPeople.SequenceEqual(relatedPeople)) return request;
        if (saveRequiresConfirmation) throw new UseCaseException("SAVE_CONFIRMATION_REQUIRED", "前の保存結果を確認中です。入力を変更する前に、一覧を更新して保存結果を確認してください。");
        return pendingSave = new SaveDeceased(Guid.NewGuid(), draftId, draftRevision, input, NullIfEmpty(Reason)) { Households = households, RelatedPeople = relatedPeople };
    }

    private SetDeceasedDeleted GetDeleteRequest(DeceasedDetails deceased)
    {
        if (string.IsNullOrWhiteSpace(Reason)) throw new UseCaseException("VALIDATION_FAILED", "削除または復元の理由を入力してください。");
        if (pendingDeletion is { } request && request.DeceasedId == deceased.Id && request.ExpectedRevision == deceased.Revision
            && request.Deleted == !deceased.IsDeleted && request.Reason == Reason) return request;
        if (deletionRequiresConfirmation) throw new UseCaseException("DELETE_CONFIRMATION_REQUIRED", "前の削除・復元結果を確認中です。一覧を更新してから操作してください。");
        return pendingDeletion = new SetDeceasedDeleted(Guid.NewGuid(), deceased.Id, deceased.Revision, !deceased.IsDeleted, Reason);
    }

    private void ClearFailedSave(SaveDeceased request)
    {
        if (pendingSave != request) return;
        pendingSave = null;
        saveRequiresConfirmation = false;
    }

    private void ClearFailedDeletion(SetDeceasedDeleted request)
    {
        if (pendingDeletion != request) return;
        pendingDeletion = null;
        deletionRequiresConfirmation = false;
    }

    private bool HasHouseholdLinkStaging() => SelectedHouseholdLink is { } selected
        ? (SelectedHouseholdOption?.Id ?? selected.HouseholdId) != selected.HouseholdId || HouseholdRelationship != (selected.RelationshipRaw ?? string.Empty)
            || HouseholdRelationshipNote != (selected.NoteRaw ?? string.Empty)
        : SelectedHouseholdOption is not null || HouseholdRelationship.Length != 0 || HouseholdRelationshipNote.Length != 0;

    private bool HasRelatedPersonStaging() => SelectedRelatedPersonLink is { } selected
        ? (SelectedRelatedPersonOption?.Id ?? selected.RelatedPersonId) != selected.RelatedPersonId || RelatedPersonRelationship != (selected.RelationshipRaw ?? string.Empty)
            || RelatedPersonRole != (selected.RoleLabelRaw ?? string.Empty) || RelatedPersonNote != (selected.NoteRaw ?? string.Empty)
        : SelectedRelatedPersonOption is not null || RelatedPersonRelationship.Length != 0 || RelatedPersonRole.Length != 0 || RelatedPersonNote.Length != 0;

    private void CommitStaging()
    {
        if (HasHouseholdLinkStaging()) CommitHouseholdLink(true);
        if (HasRelatedPersonStaging()) CommitRelatedPerson(true);
    }

    private void CommitHouseholdLink(bool requireSelection)
    {
        var id = SelectedHouseholdOption?.Id ?? SelectedHouseholdLink?.HouseholdId;
        if (id is null)
        {
            if (requireSelection) throw new UseCaseException("REFERENCE_INVALID", "世帯を選択してください。");
            return;
        }
        var value = new HouseholdRelationInput(SelectedHouseholdLink?.Id ?? Guid.NewGuid(), id.Value, NullIfEmpty(HouseholdRelationship), NullIfEmpty(HouseholdRelationshipNote));
        if (SelectedHouseholdLink is { } selected) HouseholdLinks[HouseholdLinks.IndexOf(selected)] = value; else HouseholdLinks.Add(value);
        SelectedHouseholdLink = null;
        SelectedHouseholdOption = null;
        HouseholdRelationship = HouseholdRelationshipNote = string.Empty;
    }

    private void CommitRelatedPerson(bool requireSelection)
    {
        var id = SelectedRelatedPersonOption?.Id ?? SelectedRelatedPersonLink?.RelatedPersonId;
        if (id is null)
        {
            if (requireSelection) throw new UseCaseException("REFERENCE_INVALID", "関係者を選択してください。");
            return;
        }
        if (id == SelectedPerson?.Id) throw new UseCaseException("REFERENCE_INVALID", "故人本人を関係者として追加することはできません。");
        var value = new RelatedPersonInput(SelectedRelatedPersonLink?.Id ?? Guid.NewGuid(), id.Value, NullIfEmpty(RelatedPersonRelationship), NullIfEmpty(RelatedPersonRole), NullIfEmpty(RelatedPersonNote));
        if (SelectedRelatedPersonLink is { } selected) RelatedPeople[RelatedPeople.IndexOf(selected)] = value; else RelatedPeople.Add(value);
        SelectedRelatedPersonLink = null;
        SelectedRelatedPersonOption = null;
        RelatedPersonRelationship = RelatedPersonRole = RelatedPersonNote = string.Empty;
    }

    private async Task<(IReadOnlyList<PersonDetails> People, IReadOnlyList<HouseholdDetails> Households)> ReadRelatedReferencesAsync(DeceasedDetails value, CancellationToken token)
    {
        var people = new List<PersonDetails>();
        var personIds = value.RelatedPeople.Select(link => link.RelatedPersonId).Append(value.Input.PersonId).Distinct();
        foreach (var id in personIds)
            if (await Application.SendAsync(new GetPerson(id), token) is { } person) people.Add(person);
        var households = new List<HouseholdDetails>();
        foreach (var id in value.Households.Select(link => link.HouseholdId).Distinct())
            if (await Application.SendAsync(new GetHousehold(id), token) is { } household) households.Add(household);
        return (people, households);
    }

    private void ApplyRelatedReferences(DeceasedDetails value, IReadOnlyList<PersonDetails> people, IReadOnlyList<HouseholdDetails> households)
    {
        foreach (var person in people) personNames[person.Id] = person.Input.NameRaw;
        foreach (var household in households) householdNames[household.Id] = household.Input.DisplayNameRaw;
        ReplacePersonOptions(people);
        ReplaceRelatedPersonOptions(people.Where(person => person.Id != value.Input.PersonId).ToArray());
        ReplaceHouseholdOptions(households);
    }

    private void ReplaceRecords(IReadOnlyList<DeceasedDetails> values)
    {
        IsApplyingRecords = true;
        try { DeceasedRecords.Clear(); foreach (var value in values) DeceasedRecords.Add(value); }
        finally { IsApplyingRecords = false; }
    }

    private void ReplacePersonOptions(IReadOnlyList<PersonDetails> values)
    {
        var selectedId = SelectedPerson?.Id;
        isReplacingReferenceOptions = true;
        try
        {
            PersonOptions.Clear();
            foreach (var value in values) PersonOptions.Add(value);
            if (selectedId is { } id && PersonOptions.FirstOrDefault(value => value.Id == id) is { } selected) SelectedPerson = selected;
        }
        finally { isReplacingReferenceOptions = false; }
        OnPropertyChanged(SelectedPersonChanged);
        RefreshReferenceFullAge();
    }

    private void ReplaceRelatedPersonOptions(IReadOnlyList<PersonDetails> values)
    {
        var selectedId = SelectedRelatedPersonOption?.Id;
        isReplacingReferenceOptions = true;
        try
        {
            RelatedPersonOptions.Clear();
            foreach (var value in values) RelatedPersonOptions.Add(value);
            if (selectedId is { } id && RelatedPersonOptions.FirstOrDefault(value => value.Id == id) is { } selected) SelectedRelatedPersonOption = selected;
        }
        finally { isReplacingReferenceOptions = false; }
        OnPropertyChanged(SelectedRelatedPersonOptionChanged);
    }

    private void ReplaceHouseholdOptions(IReadOnlyList<HouseholdDetails> values)
    {
        var selectedId = SelectedHouseholdOption?.Id;
        isReplacingReferenceOptions = true;
        try
        {
            HouseholdOptions.Clear();
            foreach (var value in values) HouseholdOptions.Add(value);
            if (selectedId is { } id && HouseholdOptions.FirstOrDefault(value => value.Id == id) is { } selected) SelectedHouseholdOption = selected;
        }
        finally { isReplacingReferenceOptions = false; }
        OnPropertyChanged(SelectedHouseholdOptionChanged);
    }

    private void ClearReferenceOptions()
    {
        isReplacingReferenceOptions = true;
        try
        {
            PersonOptions.Clear();
            HouseholdOptions.Clear();
            RelatedPersonOptions.Clear();
        }
        finally { isReplacingReferenceOptions = false; }
        OnPropertyChanged(SelectedPersonChanged);
        OnPropertyChanged(SelectedHouseholdOptionChanged);
        OnPropertyChanged(SelectedRelatedPersonOptionChanged);
    }

    private void OnRelationsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshRelationRows();
        OnPropertyChanged(HasDraftChanged);
    }

    private void OnHouseholdOptionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var household in HouseholdOptions) householdNames[household.Id] = household.Input.DisplayNameRaw;
        RefreshRelationRows();
    }

    private void OnPersonOptionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var person in PersonOptions) personNames[person.Id] = person.Input.NameRaw;
        foreach (var person in RelatedPersonOptions) personNames[person.Id] = person.Input.NameRaw;
        RefreshRelationRows();
    }

    private void OnDeathDateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        RefreshReferenceFullAge();
        OnPropertyChanged(HasDraftChanged);
    }

    private void RefreshReferenceFullAge()
    {
        var death = DeathDate.Build();
        if (death is null)
        {
            ReferenceFullAgeText = "参考満年齢: 没年月日が未入力のため算定できません。";
            return;
        }
        if (DeathDate.HasChanges)
        {
            ReferenceFullAgeText = "参考満年齢: 没年月日を編集中のため、保存後に算定します。";
            return;
        }

        var birth = SelectedDeceased?.BirthDate ?? SelectedPerson?.Input.BirthDate;
        var result = AgeCalculator.Calculate(birth, death);
        ReferenceFullAgeText = result.Years is { } years
            ? $"参考満年齢: {years}歳（確認済みの生没年月日から算出）"
            : result.UnavailableReason switch
            {
                "BirthDateMissing" => "参考満年齢: 生年月日が未登録のため算定できません。",
                "BirthDateNotConfirmed" => "参考満年齢: 生年月日が未確認のため算定できません。",
                "DeathDateNotConfirmed" => "参考満年齢: 没年月日が未確認のため算定できません。",
                "DeathBeforeBirth" => "参考満年齢: 没年月日が生年月日より前のため算定できません。",
                "BirthDateIncompleteOrInvalid" => "参考満年齢: 生年月日が不完全または無効のため算定できません。",
                _ => "参考満年齢: 没年月日が不完全または無効のため算定できません。"
            };
    }

    private void RefreshRelationRows()
    {
        HouseholdLinkRows.Clear();
        var householdNumber = 0;
        foreach (var link in HouseholdLinks)
        {
            householdNumber++;
            HouseholdLinkRows.Add(new(link, householdNames.GetValueOrDefault(link.HouseholdId, "世帯名を読み込めていません"), householdNumber));
        }
        RelatedPersonRows.Clear();
        var personNumber = 0;
        foreach (var link in RelatedPeople)
        {
            personNumber++;
            RelatedPersonRows.Add(new(link, personNames.GetValueOrDefault(link.RelatedPersonId, "氏名を読み込めていません"), personNumber));
        }
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;

    protected override void NotifyCommands()
    {
        base.NotifyCommands();
        OnPropertyChanged(IsAdministratorChanged);
        OnPropertyChanged(CanRemoveChanged);
        OnPropertyChanged(CanEditDraftChanged);
        OnPropertyChanged(CanSelectPersonChanged);
        NewDeceasedCommand.NotifyCanExecuteChanged();
        CancelEditCommand.NotifyCanExecuteChanged();
        SearchPeopleCommand.NotifyCanExecuteChanged();
        SearchHouseholdsCommand.NotifyCanExecuteChanged();
        SearchRelatedPeopleCommand.NotifyCanExecuteChanged();
        AddOrUpdateHouseholdLinkCommand.NotifyCanExecuteChanged();
        AddOrUpdateRelatedPersonCommand.NotifyCanExecuteChanged();
        RemoveHouseholdLinkCommand.NotifyCanExecuteChanged();
        RemoveRelatedPersonCommand.NotifyCanExecuteChanged();
        ToggleTrashCommand.NotifyCanExecuteChanged();
        SetDeceasedDeletedCommand.NotifyCanExecuteChanged();
    }
}
