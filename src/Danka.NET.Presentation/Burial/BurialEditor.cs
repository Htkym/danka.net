using System.Collections.ObjectModel;
using System.ComponentModel;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Maps;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Presentation;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Burial;

/// <summary>Edits burial sites, their location hierarchy, spaces, and their current records.</summary>
[ViewModel]
public sealed partial class BurialEditor : WorkspaceEditor
{
    private static readonly PropertyChangedEventArgs HasDraftChanged = new(nameof(HasDraft));
    private static readonly PropertyChangedEventArgs CanAdminChanged = new(nameof(CanAdmin));
    private static readonly PropertyChangedEventArgs CanEditSiteChanged = new(nameof(CanEditSite));
    private static readonly PropertyChangedEventArgs CanEditLocationChanged = new(nameof(CanEditLocation));
    private static readonly PropertyChangedEventArgs CanEditLocationParentChanged = new(nameof(CanEditLocationParent));
    private static readonly PropertyChangedEventArgs CanEditLocationKindChanged = new(nameof(CanEditLocationKind));
    private static readonly PropertyChangedEventArgs CanEditSpaceChanged = new(nameof(CanEditSpace));
    private static readonly PropertyChangedEventArgs CanEditNumberingScopeChanged = new(nameof(CanEditNumberingScope));
    private static readonly PropertyChangedEventArgs PageChanged = new(nameof(Page));
    private static readonly PropertyChangedEventArgs HasPreviousPageChanged = new(nameof(HasPreviousPage));
    private static readonly PropertyChangedEventArgs HasNextPageChanged = new(nameof(HasNextPage));
    private BurialSiteInput? siteBaseline;
    private LocationInput? locationBaseline;
    private BurialSpaceInput? spaceBaseline;
    private BurialRightInput? rightBaseline;
    private IntermentInput? intermentBaseline;
    private Guid siteId;
    private long siteRevision;
    private Guid locationId;
    private long locationRevision;
    private Guid spaceId;
    private long spaceRevision;
    private int skip;
    private bool applying;
    private bool editingRight;
    private bool editingInterment;
    private Guid activeAccountId;
    private readonly IDispatcher dispatcher;
    private SaveBurialSite? pendingSite;
    private SaveLocation? pendingLocation;
    private SaveBurialSpace? pendingSpace;
    private RecordBurialRight? pendingRight;
    private RecordInterment? pendingInterment;
    private bool siteWasSubmitted, locationWasSubmitted, spaceWasSubmitted, rightWasSubmitted, intermentWasSubmitted;

    public BurialEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction)
        : base(application, session, dispatcher, interaction)
    {
        this.dispatcher = dispatcher;
        Sites = [];
        Locations = [];
        Spaces = [];
        Scopes = [];
        Households = [];
        People = [];
        Deceased = [];
        Rights = [];
        Interments = [];
        PublishedMapTargets = [];
        PublishedMapStatusText = string.Empty;
        SiteKinds = Enum.GetValues<BurialSiteKind>();
        LocationKinds = Enum.GetValues<LocationKind>().Where(static value => value != LocationKind.Root).ToArray();
        SpaceKinds = Enum.GetValues<BurialSpaceKind>();
        UsageStatuses = Enum.GetValues<UsageStatus>();
        CheckStatuses = Enum.GetValues<VerificationStatus>();
        RestrictionStatuses = Enum.GetValues<RestrictionStatus>();
        SiteName = SiteNote = LocationName = LocationCode = LocationSortOrderText = SpaceCode = CheckReason = RestrictionNote = SpaceNote = ChangeReason = string.Empty;
        HouseholdSearchText = PersonSearchText = DeceasedSearchText = ContactNote = RightReason = IntermentNote = IntermentReason = string.Empty;
        SiteKind = BurialSiteKind.Cemetery;
        LocationKind = LocationKind.Area;
        SpaceKind = BurialSpaceKind.GravePlot;
        UsageStatus = UsageStatus.Unknown;
        CheckStatus = VerificationStatus.Unverified;
        RestrictionStatus = RestrictionStatus.Unknown;
        KnownSince = new HistoricalDateEditor();
        IntermentDate = new HistoricalDateEditor();
        KnownSince.PropertyChanged += (_, _) => OnDraftChanged();
        IntermentDate.PropertyChanged += (_, _) => OnDraftChanged();
        StatusText = "墓所・納骨堂を選択して、区画を検索してください。";
    }

    public override string Title => "墓所・納骨堂";
    public ObservableCollection<BurialSiteDetails> Sites { get; }
    public ObservableCollection<LocationDetails> Locations { get; }
    public ObservableCollection<BurialSpaceDetails> Spaces { get; }
    public ObservableCollection<BurialReferenceOption> Scopes { get; }
    public ObservableCollection<BurialReferenceOption> Households { get; }
    public ObservableCollection<BurialReferenceOption> People { get; }
    public ObservableCollection<BurialReferenceOption> Deceased { get; }
    public ObservableCollection<BurialRightDisplay> Rights { get; }
    public ObservableCollection<IntermentDisplay> Interments { get; }
    public ObservableCollection<PublishedMapTarget> PublishedMapTargets { get; }
    public IReadOnlyList<BurialSiteKind> SiteKinds { get; }
    public IReadOnlyList<LocationKind> LocationKinds { get; }
    public IReadOnlyList<BurialSpaceKind> SpaceKinds { get; }
    public IReadOnlyList<UsageStatus> UsageStatuses { get; }
    public IReadOnlyList<VerificationStatus> CheckStatuses { get; }
    public IReadOnlyList<RestrictionStatus> RestrictionStatuses { get; }
    public HistoricalDateEditor KnownSince { get; }
    public HistoricalDateEditor IntermentDate { get; }

    [Observable] public partial BurialSiteDetails? SelectedSite { get; private set; }
    [Observable] public partial LocationDetails? SelectedLocation { get; private set; }
    [Observable] public partial BurialSpaceDetails? SelectedSpace { get; private set; }
    [Observable, Notify(nameof(CanOpenPublishedMap)), NotifyCanExecuteFor(nameof(OpenPublishedMapCommand))]
    public partial PublishedMapTarget? SelectedPublishedMapTarget { get; private set; }
    [Observable] public partial string PublishedMapStatusText { get; private set; }
    [Observable] public partial BurialRightDisplay? SelectedRight { get; private set; }
    [Observable] public partial IntermentDisplay? SelectedInterment { get; private set; }
    [Observable, Notify(nameof(HasDraft))] public partial BurialReferenceOption? LocationParent { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial BurialReferenceOption? NumberingScope { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial BurialReferenceOption? RightHousehold { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial BurialReferenceOption? RightHolder { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial BurialReferenceOption? RightContact { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial BurialReferenceOption? IntermentDeceased { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string SiteName { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial BurialSiteKind SiteKind { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string SiteNote { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string LocationName { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial LocationKind LocationKind { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string LocationCode { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string LocationSortOrderText { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string SpaceCode { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial BurialSpaceKind SpaceKind { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial UsageStatus UsageStatus { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial VerificationStatus CheckStatus { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string CheckReason { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial RestrictionStatus RestrictionStatus { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string RestrictionNote { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string SpaceNote { get; set; }
    [Observable] public partial string ChangeReason { get; set; }
    [Observable] public partial string SearchText { get; set; }
    [Observable] public partial bool IsTrashVisible { get; private set; }
    [Observable] public partial string HouseholdSearchText { get; set; }
    [Observable] public partial string PersonSearchText { get; set; }
    [Observable] public partial string DeceasedSearchText { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string ContactNote { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string RightReason { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string IntermentNote { get; set; }
    [Observable, Notify(nameof(HasDraft))] public partial string IntermentReason { get; set; }
    [Observable] public partial bool IsEditingSite { get; private set; }
    [Observable] public partial bool IsEditingLocation { get; private set; }
    [Observable] public partial bool IsEditingSpace { get; private set; }

    public bool CanAdmin => CanRead && Session.Current is { } user && RolePermissions.Allows(user.Role, Permission.DeleteOrRestore);
    public bool CanOpenPublishedMap => CanRead && SelectedSpace?.IsDeleted == false && SelectedPublishedMapTarget is not null && NavigateToPublishedMapAsync is not null;
    public bool CanEditSite => IsEditingSite;
    public bool CanEditLocation => IsEditingLocation;
    public bool CanEditLocationParent => CanEditLocation && locationId == Guid.Empty;
    public bool CanEditLocationKind => CanEditLocation && locationId == Guid.Empty;
    public bool CanEditSpace => IsEditingSpace && SelectedSpace?.IsDeleted != true;
    public bool CanEditNumberingScope => CanEditSpace && spaceId == Guid.Empty;
    public bool IsApplyingSelection => applying;
    public int Page => skip / 100 + 1;
    public bool HasPreviousPage => skip > 0;
    public bool HasNextPage => Spaces.Count == 100;
    public override bool HasDraft => IsEditingSite && new BurialSiteInput(SiteName, SiteKind, EmptyToNull(SiteNote)) != siteBaseline
        || IsEditingLocation && BuildLocationInput() != locationBaseline
        || IsEditingSpace && BuildSpaceInput() != spaceBaseline
        || editingRight && (BuildRightInput() != rightBaseline || KnownSince.HasChanges || SelectedRight is not null && !string.IsNullOrWhiteSpace(RightReason))
        || editingInterment && (BuildIntermentInput() != intermentBaseline || IntermentDate.HasChanges || SelectedInterment is not null && !string.IsNullOrWhiteSpace(IntermentReason));

    protected override async Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        var retainDraft = HasDraft;
        var sites = await Application.SendAsync(new GetBurialSites(), cancellationToken);
        Apply(lease, () =>
        {
            Replace(Sites, sites);
            if (retainDraft) return;
            var site = sites.FirstOrDefault(value => value.Id == SelectedSite?.Id) ?? sites.FirstOrDefault();
            SelectedSite = site;
        });
        if (retainDraft) return;
        if (SelectedSite is not null) await LoadSiteCoreAsync(lease, SelectedSite, cancellationToken);
        else Apply(lease, ClearPrivateLists);
    }

    protected override async Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (editingRight && (BuildRightInput() != rightBaseline || KnownSince.HasChanges || SelectedRight is not null && !string.IsNullOrWhiteSpace(RightReason)))
        {
            await SaveRightCoreAsync(lease, SelectedRight is not null, cancellationToken);
            return;
        }
        if (editingInterment && (BuildIntermentInput() != intermentBaseline || IntermentDate.HasChanges || SelectedInterment is not null && !string.IsNullOrWhiteSpace(IntermentReason)))
        {
            await SaveIntermentCoreAsync(lease, SelectedInterment is not null, cancellationToken);
            return;
        }
        if (IsEditingSpace) { await SaveSpaceCoreAsync(lease, cancellationToken); return; }
        if (IsEditingLocation) { await SaveLocationCoreAsync(lease, cancellationToken); return; }
        if (IsEditingSite) { await SaveSiteCoreAsync(lease, cancellationToken); return; }
        throw new UseCaseException("VALIDATION_FAILED", "保存する入力を選択してください。");
    }

    protected override void ClearDraft()
    {
        ClearPendingRequests();
        applying = true;
        siteId = locationId = spaceId = Guid.Empty;
        siteRevision = locationRevision = spaceRevision = 0;
        siteBaseline = null; locationBaseline = null; spaceBaseline = null;
        rightBaseline = null; intermentBaseline = null; editingRight = editingInterment = false;
        SelectedSite = null; SelectedLocation = null; SelectedSpace = null; SelectedRight = null; SelectedInterment = null;
        IsEditingSite = IsEditingLocation = IsEditingSpace = false;
        SiteName = SiteNote = LocationName = LocationCode = LocationSortOrderText = SpaceCode = CheckReason = RestrictionNote = SpaceNote = ChangeReason = string.Empty;
        ContactNote = RightReason = IntermentNote = IntermentReason = string.Empty;
        RightHousehold = RightHolder = RightContact = IntermentDeceased = LocationParent = NumberingScope = null;
        KnownSince.Load(null); IntermentDate.Load(null);
        applying = false;
        OnPropertyChanged(HasDraftChanged);
    }

    protected override void ClearPrivateLists()
    {
        var retainDraft = Session.Current is null && HasDraft;
        applying = true;
        Sites.Clear(); Locations.Clear(); Spaces.Clear(); Scopes.Clear(); Households.Clear(); People.Clear(); Deceased.Clear(); Rights.Clear(); Interments.Clear();
        if (!retainDraft)
        {
            SelectedSite = null; SelectedLocation = null; SelectedSpace = null; SelectedRight = null; SelectedInterment = null;
            LocationParent = NumberingScope = RightHousehold = RightHolder = RightContact = IntermentDeceased = null;
        }
        SearchText = HouseholdSearchText = PersonSearchText = DeceasedSearchText = string.Empty;
        ClearPublishedMapTargets();
        IsTrashVisible = false; skip = 0;
        if (!retainDraft) ClearPendingRequests();
        applying = false;
        OnPropertyChanged(PageChanged); OnPropertyChanged(HasPreviousPageChanged); OnPropertyChanged(HasNextPageChanged);
    }

    protected override async ValueTask OnActivatedAsync(ActivationScope scope, CancellationToken cancellationToken)
    {
        await base.OnActivatedAsync(scope, cancellationToken);
        activeAccountId = Session.Current?.UserId ?? Guid.Empty;
        EventHandler changed = (_, _) =>
        {
            dispatcher.Post(() =>
            {
                var current = Session.Current?.UserId ?? Guid.Empty;
                if (current != Guid.Empty && activeAccountId != Guid.Empty && current != activeAccountId) Reset();
                activeAccountId = current == Guid.Empty ? activeAccountId : current;
                OnPropertyChanged(CanAdminChanged);
            });
        };
        Session.Changed += changed;
        scope.Add(Disposable.Create(() => Session.Changed -= changed));
    }

    public async Task<bool> SelectSiteAsync(BurialSiteDetails? site, CancellationToken cancellationToken = default)
    {
        if (site is null || site.Id == SelectedSite?.Id) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, async (lease, token) =>
        {
            Apply(lease, () => SelectedSite = site);
            await LoadSiteCoreAsync(lease, site, token);
        }, cancellationToken);
        return true;
    }

    public async Task<bool> SelectLocationAsync(LocationDetails? location, CancellationToken cancellationToken = default)
    {
        if (location is null || location.Id == SelectedLocation?.Id) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, (lease, _) =>
        {
            Apply(lease, () => LoadLocationDraft(location));
            return Task.CompletedTask;
        }, cancellationToken);
        return true;
    }

    public async Task<bool> SelectSpaceAsync(BurialSpaceDetails? space, CancellationToken cancellationToken = default,
        bool refreshIfSelected = false, bool useProvidedDetails = false)
    {
        if (space is null || !refreshIfSelected && space.Id == SelectedSpace?.Id) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, async (lease, token) =>
        {
            var detail = space.IsDeleted || useProvidedDetails ? space : await Application.SendAsync(new GetBurialSpace(space.Id), token);
            if (detail is null) throw new UseCaseException("RECORD_NOT_FOUND", "区画が見つかりません。");
            var resolved = await ResolveSpaceAsync(detail, token);
            var maps = detail.IsDeleted ? null : await Application.SendAsync(new GetPublishedMapTargets(detail.Id), token);
            Apply(lease, () =>
            {
                LoadSpaceDraft(detail, resolved);
                SetPublishedMapTargets(maps);
            });
        }, cancellationToken);
        return true;
    }

    public async Task<bool> SelectRightAsync(BurialRightDisplay? right, CancellationToken cancellationToken = default)
    {
        if (right == SelectedRight) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, (lease, _) =>
        {
            Apply(lease, () => LoadRightDraft(right));
            return Task.CompletedTask;
        }, cancellationToken);
        return true;
    }

    public async Task<bool> SelectIntermentAsync(IntermentDisplay? interment, CancellationToken cancellationToken = default)
    {
        if (interment == SelectedInterment) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        await RunAsync(Permission.Read, (lease, _) =>
        {
            Apply(lease, () => LoadIntermentDraft(interment));
            return Task.CompletedTask;
        }, cancellationToken);
        return true;
    }

    [Command(CanExecute = nameof(CanRead))]
    private Task SearchSpacesAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, (lease, token) => LoadSpacesCoreAsync(lease, token), cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task PreviousPageAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        if (skip == 0) return;
        Apply(lease, () => skip -= 100);
        await LoadSpacesCoreAsync(lease, token);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task NextPageAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        if (Spaces.Count < 100) return;
        Apply(lease, () => skip += 100);
        await LoadSpacesCoreAsync(lease, token);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanAdmin))]
    private Task ToggleTrashAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, async (lease, token) =>
    {
        Apply(lease, () => { IsTrashVisible = !IsTrashVisible; skip = 0; });
        await LoadSpacesCoreAsync(lease, token);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private async Task NewSiteAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(Permission.EditLedger, (lease, _) =>
        {
            Apply(lease, NewSiteDraft);
            return Task.CompletedTask;
        }, cancellationToken);
    }

    [Command(CanExecute = nameof(CanWrite))]
    private async Task NewLocationAsync(CancellationToken cancellationToken)
    {
        var site = SelectedSite;
        var location = SelectedLocation;
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(Permission.EditLedger, async (lease, token) =>
        {
            await RestoreSelectionAfterDiscardAsync(lease, site, location, token);
            Apply(lease, NewLocationDraft);
        }, cancellationToken);
    }

    [Command(CanExecute = nameof(CanWrite))]
    private async Task NewSpaceAsync(CancellationToken cancellationToken)
    {
        var site = SelectedSite;
        var location = SelectedLocation;
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(Permission.EditLedger, async (lease, token) =>
        {
            await RestoreSelectionAfterDiscardAsync(lease, site, location, token);
            Apply(lease, NewSpaceDraft);
        }, cancellationToken);
    }

    [Command(CanExecute = nameof(CanRead))]
    private async Task ReloadWithConfirmationAsync(CancellationToken cancellationToken)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RefreshAsync(cancellationToken);
    }

    [Command(CanExecute = nameof(CanRead))]
    private Task DiscardDraftAsync(CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        if (!HasDraft || !await Interaction.ConfirmAsync("入力を取り消す", "未保存の入力を取り消します。", token)) return;
        Apply(lease, ClearDraft);
        await RefreshCoreAsync(lease, token);
        Apply(lease, () => StatusText = "入力を取り消しました。");
    }, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private Task SaveSiteAsync(CancellationToken cancellationToken) => RunAsync(Permission.EditLedger, SaveSiteCoreAsync, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private Task SaveLocationAsync(CancellationToken cancellationToken) => RunAsync(Permission.EditLedger, SaveLocationCoreAsync, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private Task SaveSpaceAsync(CancellationToken cancellationToken) => RunAsync(Permission.EditLedger, SaveSpaceCoreAsync, cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task SearchHouseholdsAsync(CancellationToken cancellationToken) => SearchReferencesAsync(new GetHouseholds(HouseholdSearchText, Take: 100), Households, value => new(value.Id, value.Input.DisplayNameRaw), cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task SearchPeopleAsync(CancellationToken cancellationToken) => SearchReferencesAsync(new GetPeople(PersonSearchText, Take: 100), People, value => new(value.Id, value.Input.NameRaw), cancellationToken);

    [Command(CanExecute = nameof(CanRead))]
    private Task SearchDeceasedAsync(CancellationToken cancellationToken) => SearchReferencesAsync(new GetDeceasedRecords(DeceasedSearchText, Take: 100), Deceased, value => new(value.Id, value.Input.SecularNameRaw), cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private Task RecordRightAsync(CancellationToken cancellationToken) => RunAsync(Permission.EditLedger, (lease, token) => SaveRightCoreAsync(lease, false, token), cancellationToken);

    [Command(CanExecute = nameof(CanAdmin))]
    private Task CorrectRightAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, (lease, token) => SaveRightCoreAsync(lease, true, token), cancellationToken);

    [Command(CanExecute = nameof(CanAdmin))]
    private Task VoidRightAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, async (lease, token) =>
    {
        if (!CanEditSpace) throw new UseCaseException("RECORD_DELETED", "削除済みの区画の使用権は変更できません。");
        var selected = SelectedRight?.Details ?? throw new UseCaseException("VALIDATION_FAILED", "無効にする使用権を選択してください。");
        if (selected.Status != CurrentRecordStatus.Current) throw new UseCaseException("VALIDATION_FAILED", "現在の記録だけを無効にできます。");
        if (!await Interaction.ConfirmAsync("使用権を無効にする", "選択した現在の使用権を無効にします。理由は監査記録に残ります。", token)) return;
        await Application.SendAsync(new VoidBurialRight(Guid.NewGuid(), selected.Id, selected.Revision, RightReason), token);
        await ReloadSelectedSpaceAsync(lease, token);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanWrite))]
    private Task RecordIntermentAsync(CancellationToken cancellationToken) => RunAsync(Permission.EditLedger, (lease, token) => SaveIntermentCoreAsync(lease, false, token), cancellationToken);

    [Command(CanExecute = nameof(CanAdmin))]
    private Task CorrectIntermentAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, (lease, token) => SaveIntermentCoreAsync(lease, true, token), cancellationToken);

    [Command(CanExecute = nameof(CanAdmin))]
    private Task VoidIntermentAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, async (lease, token) =>
    {
        if (!CanEditSpace) throw new UseCaseException("RECORD_DELETED", "削除済みの区画の納骨記録は変更できません。");
        var selected = SelectedInterment?.Details ?? throw new UseCaseException("VALIDATION_FAILED", "無効にする納骨記録を選択してください。");
        if (selected.Status != CurrentRecordStatus.Current) throw new UseCaseException("VALIDATION_FAILED", "現在の記録だけを無効にできます。");
        if (!await Interaction.ConfirmAsync("納骨記録を無効にする", "選択した現在の納骨記録を無効にします。理由は監査記録に残ります。", token)) return;
        await Application.SendAsync(new VoidInterment(Guid.NewGuid(), selected.Id, selected.Revision, IntermentReason), token);
        await ReloadSelectedSpaceAsync(lease, token);
    }, cancellationToken);

    [Command(CanExecute = nameof(CanAdmin))]
    private Task SetSpaceDeletedAsync(CancellationToken cancellationToken) => RunAsync(Permission.DeleteOrRestore, async (lease, token) =>
    {
        var selected = SelectedSpace ?? throw new UseCaseException("VALIDATION_FAILED", "削除または復元する区画を選択してください。");
        if (HasDraft) throw new UseCaseException("DRAFT_EXISTS", "未保存の入力を保存または取り消してから削除または復元してください。");
        var deleted = !selected.IsDeleted;
        var action = deleted ? "削除" : "復元";
        if (!await Interaction.ConfirmAsync($"区画を{action}する", $"{selected.Input.CodeRaw} を{action}します。理由は監査記録に残ります。", token)) return;
        await Application.SendAsync(new SetBurialSpaceDeleted(Guid.NewGuid(), selected.Id, selected.Revision, deleted, ChangeReason), token);
        Apply(lease, () => { SelectedSpace = null; IsEditingSpace = false; });
        await LoadSpacesCoreAsync(lease, token);
    }, cancellationToken);

    private async Task LoadSiteCoreAsync(SessionLease lease, BurialSiteDetails site, CancellationToken token, Action? accepted = null)
    {
        var locations = await Application.SendAsync(new GetLocations(site.Id), token);
        var spaces = await Application.SendAsync(new GetBurialSpaces(site.Id, site.RootNodeId, SearchText, IsTrashVisible, 0, 100), token);
        Apply(lease, () =>
        {
            SelectedSite = site;
            Replace(Locations, locations.OrderBy(value => value.SortOrder).ThenBy(value => value.NameRaw));
            Replace(Scopes, Locations.Select(value => new BurialReferenceOption(value.Id, value.NameRaw)));
            LoadSiteDraft(site);
            LoadLocationDraft(Locations.FirstOrDefault(value => value.Id == site.RootNodeId));
            skip = 0;
            Replace(Spaces, spaces);
            accepted?.Invoke();
            OnPropertyChanged(PageChanged); OnPropertyChanged(HasPreviousPageChanged); OnPropertyChanged(HasNextPageChanged);
        });
    }

    private async Task LoadSpacesCoreAsync(SessionLease lease, CancellationToken token)
    {
        var values = await Application.SendAsync(new GetBurialSpaces(SelectedSite?.Id, SelectedLocation?.Id, SearchText, IsTrashVisible, skip, 100), token);
        Apply(lease, () =>
        {
            Replace(Spaces, values);
            OnPropertyChanged(PageChanged); OnPropertyChanged(HasPreviousPageChanged); OnPropertyChanged(HasNextPageChanged);
        });
    }

    private async Task SaveSiteCoreAsync(SessionLease lease, CancellationToken token)
    {
        if (!CanEditSite) throw new UseCaseException("VALIDATION_FAILED", "施設を選択または新規作成してください。");
        var request = GetSaveSiteRequest(new(SiteName, SiteKind, EmptyToNull(SiteNote)), EmptyToNull(ChangeReason));
        var retry = siteWasSubmitted; siteWasSubmitted = true;
        LedgerSaveResult saved;
        try { saved = await Application.SendAsync(request, token); }
        catch (UseCaseException) when (!retry) { pendingSite = null; throw; }
        var sites = await Application.SendAsync(new GetBurialSites(), token);
        var confirmed = sites.SingleOrDefault(value => value.Id == saved.Id && value.Revision == saved.Revision && value.Input == request.Input);
        if (confirmed is null) throw new UseCaseException("SAVE_STATUS_UNKNOWN", "保存結果を確認できませんでした。入力を保持したまま再読み込みしてください。");
        await LoadSiteCoreAsync(lease, confirmed, token, () =>
        {
            Replace(Sites, sites); pendingSite = null;
            ChangeReason = string.Empty; StatusText = "施設を保存しました。";
        });
    }

    private async Task SaveLocationCoreAsync(SessionLease lease, CancellationToken token)
    {
        if (!CanEditLocation) throw new UseCaseException("VALIDATION_FAILED", "階層を選択または新規作成してください。");
        if (!int.TryParse(LocationSortOrderText, out _)) throw new UseCaseException("VALIDATION_FAILED", "表示順は整数で入力してください。");
        var input = BuildLocationInput();
        if (!CanEditLocationParent && input.ParentId != locationBaseline?.ParentId || !CanEditLocationKind && input.Kind != locationBaseline?.Kind)
            throw new UseCaseException("VALIDATION_FAILED", "既存の階層では親と種類を変更できません。");
        var request = GetSaveLocationRequest(input, EmptyToNull(ChangeReason));
        var retry = locationWasSubmitted; locationWasSubmitted = true;
        LedgerSaveResult saved;
        try { saved = await Application.SendAsync(request, token); }
        catch (UseCaseException) when (!retry) { pendingLocation = null; throw; }
        var locations = await Application.SendAsync(new GetLocations(request.Input.BurialSiteId), token);
        var confirmed = locations.SingleOrDefault(value => value.Id == saved.Id && value.Revision == saved.Revision && ToInput(value) == request.Input);
        if (confirmed is null) throw new UseCaseException("SAVE_STATUS_UNKNOWN", "保存結果を確認できませんでした。入力を保持したまま再読み込みしてください。");
        Apply(lease, () =>
        {
            Replace(Locations, locations.OrderBy(value => value.SortOrder).ThenBy(value => value.NameRaw));
            Replace(Scopes, Locations.Select(value => new BurialReferenceOption(value.Id, value.NameRaw)));
            LoadLocationDraft(confirmed);
            pendingLocation = null;
            ChangeReason = string.Empty;
            StatusText = "階層を保存しました。";
        });
    }

    private async Task SaveSpaceCoreAsync(SessionLease lease, CancellationToken token)
    {
        if (!CanEditSpace) throw new UseCaseException("RECORD_DELETED", "削除済みの区画は編集できません。");
        var input = BuildSpaceInput();
        if (!CanEditNumberingScope && input.NumberingScopeNodeId != spaceBaseline?.NumberingScopeNodeId)
            throw new UseCaseException("VALIDATION_FAILED", "既存の区画では番号範囲を変更できません。");
        var request = GetSaveSpaceRequest(input, EmptyToNull(ChangeReason));
        var retry = spaceWasSubmitted; spaceWasSubmitted = true;
        LedgerSaveResult saved;
        try { saved = await Application.SendAsync(request, token); }
        catch (UseCaseException) when (!retry) { pendingSpace = null; throw; }
        var detail = await Application.SendAsync(new GetBurialSpace(saved.Id), token);
        if (detail is null || detail.Id != saved.Id || detail.Revision != saved.Revision || detail.Input != request.Input)
            throw new UseCaseException("SAVE_STATUS_UNKNOWN", "保存結果を確認できませんでした。入力を保持したまま再読み込みしてください。");
        var resolved = await ResolveSpaceAsync(detail, token);
        Apply(lease, () => { LoadSpaceDraft(detail, resolved); pendingSpace = null; ChangeReason = string.Empty; StatusText = "区画を保存しました。"; });
        await LoadSpacesCoreAsync(lease, token);
    }

    private async Task SaveRightCoreAsync(SessionLease lease, bool correction, CancellationToken token)
    {
        if (!CanEditSpace) throw new UseCaseException("RECORD_DELETED", "削除済みの区画には使用権を記録できません。");
        var space = SelectedSpace ?? throw new UseCaseException("VALIDATION_FAILED", "区画を選択してください。");
        var prior = correction ? SelectedRight?.Details : null;
        if (correction && prior?.Status != CurrentRecordStatus.Current) throw new UseCaseException("VALIDATION_FAILED", "訂正する現在の使用権を選択してください。");
        var request = GetRecordRightRequest(new(space.Id, RightHousehold?.Id, RightHolder?.Id, RightContact?.Id, EmptyToNull(ContactNote), KnownSince.Build()), prior?.Id, prior?.Revision ?? 0, correction ? RightReason : null);
        var retry = rightWasSubmitted; rightWasSubmitted = true;
        LedgerSaveResult saved;
        try { saved = await Application.SendAsync(request, token); }
        catch (UseCaseException) when (!retry) { pendingRight = null; throw; }
        var detail = await Application.SendAsync(new GetBurialSpace(space.Id), token);
        if (detail is null || detail.Rights.SingleOrDefault(value => value.Id == saved.Id) is not { } confirmed || confirmed.Input != request.Input
            || confirmed.CorrectsRecordId != request.CorrectsRecordId || confirmed.EntryKind != (correction ? EntryKind.Correction : EntryKind.Baseline))
            throw new UseCaseException("SAVE_STATUS_UNKNOWN", "保存結果を確認できませんでした。入力を保持したまま再読み込みしてください。");
        var resolved = await ResolveSpaceAsync(detail, token);
        Apply(lease, () => { LoadSpaceDraft(detail, resolved); pendingRight = null; });
        await LoadSpacesCoreAsync(lease, token);
    }

    private async Task SaveIntermentCoreAsync(SessionLease lease, bool correction, CancellationToken token)
    {
        if (!CanEditSpace) throw new UseCaseException("RECORD_DELETED", "削除済みの区画には納骨記録を追加できません。");
        var space = SelectedSpace ?? throw new UseCaseException("VALIDATION_FAILED", "区画を選択してください。");
        var prior = correction ? SelectedInterment?.Details : null;
        if (correction && prior?.Status != CurrentRecordStatus.Current) throw new UseCaseException("VALIDATION_FAILED", "訂正する現在の納骨記録を選択してください。");
        var deceased = IntermentDeceased?.Id ?? throw new UseCaseException("VALIDATION_FAILED", "故人を選択してください。");
        var request = GetRecordIntermentRequest(new(deceased, space.Id, IntermentDate.Build(), EmptyToNull(IntermentNote)), prior?.Id, prior?.Revision ?? 0, correction ? IntermentReason : null);
        var retry = intermentWasSubmitted; intermentWasSubmitted = true;
        LedgerSaveResult saved;
        try { saved = await Application.SendAsync(request, token); }
        catch (UseCaseException) when (!retry) { pendingInterment = null; throw; }
        var detail = await Application.SendAsync(new GetBurialSpace(space.Id), token);
        if (detail is null || detail.Interments.SingleOrDefault(value => value.Id == saved.Id) is not { } confirmed || confirmed.Input != request.Input
            || confirmed.CorrectsRecordId != request.CorrectsRecordId || confirmed.EntryKind != (correction ? EntryKind.Correction : EntryKind.Baseline))
            throw new UseCaseException("SAVE_STATUS_UNKNOWN", "保存結果を確認できませんでした。入力を保持したまま再読み込みしてください。");
        var resolved = await ResolveSpaceAsync(detail, token);
        Apply(lease, () => { LoadSpaceDraft(detail, resolved); pendingInterment = null; });
        await LoadSpacesCoreAsync(lease, token);
    }

    private async Task ReloadSelectedSpaceAsync(SessionLease lease, CancellationToken token)
    {
        var id = SelectedSpace?.Id ?? throw new UseCaseException("RECORD_NOT_FOUND", "区画が見つかりません。");
        var detail = await Application.SendAsync(new GetBurialSpace(id), token);
        if (detail is null) throw new UseCaseException("RECORD_NOT_FOUND", "区画が見つかりません。");
        var resolved = await ResolveSpaceAsync(detail, token);
        Apply(lease, () => { LoadSpaceDraft(detail, resolved); RightReason = IntermentReason = string.Empty; StatusText = "記録を保存しました。"; });
        await LoadSpacesCoreAsync(lease, token);
    }

    private async Task<ResolvedSpace> ResolveSpaceAsync(BurialSpaceDetails detail, CancellationToken token)
    {
        var rights = new List<BurialRightDisplay>(detail.Rights.Count);
        foreach (var right in detail.Rights)
        {
            var household = right.Input.HouseholdId is { } householdId ? await Application.SendAsync(new GetHousehold(householdId), token) : null;
            var holder = right.Input.HolderPersonId is { } holderId ? await Application.SendAsync(new GetPerson(holderId), token) : null;
            var contact = right.Input.ContactPersonId is { } contactId ? await Application.SendAsync(new GetPerson(contactId), token) : null;
            rights.Add(new(right, household?.Input.DisplayNameRaw ?? string.Empty, holder?.Input.NameRaw ?? string.Empty, contact?.Input.NameRaw ?? string.Empty));
        }
        var interments = new List<IntermentDisplay>(detail.Interments.Count);
        foreach (var interment in detail.Interments)
        {
            var deceased = await Application.SendAsync(new GetDeceased(interment.Input.DeceasedRecordId), token);
            interments.Add(new(interment, deceased?.Input.SecularNameRaw ?? string.Empty));
        }
        return new(rights, interments);
    }

    private async Task RestoreSelectionAfterDiscardAsync(SessionLease lease, BurialSiteDetails? site, LocationDetails? location, CancellationToken token)
    {
        if (SelectedSite is not null || site is null) return;
        await LoadSiteCoreAsync(lease, site, token);
        if (location is { } previous && Locations.FirstOrDefault(value => value.Id == previous.Id) is { } restored)
            Apply(lease, () => LoadLocationDraft(restored));
    }

    private Task SearchReferencesAsync(GetHouseholds request, ObservableCollection<BurialReferenceOption> destination, Func<HouseholdDetails, BurialReferenceOption> projector, CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var values = await Application.SendAsync(request, token);
        Apply(lease, () => Replace(destination, values.Select(projector)));
    }, cancellationToken);

    private Task SearchReferencesAsync(GetPeople request, ObservableCollection<BurialReferenceOption> destination, Func<PersonDetails, BurialReferenceOption> projector, CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var values = await Application.SendAsync(request, token);
        Apply(lease, () => Replace(destination, values.Select(projector)));
    }, cancellationToken);

    private Task SearchReferencesAsync(GetDeceasedRecords request, ObservableCollection<BurialReferenceOption> destination, Func<DeceasedDetails, BurialReferenceOption> projector, CancellationToken cancellationToken) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var values = await Application.SendAsync(request, token);
        Apply(lease, () => Replace(destination, values.Select(projector)));
    }, cancellationToken);

    private void LoadSiteDraft(BurialSiteDetails site)
    {
        applying = true;
        siteId = site.Id; siteRevision = site.Revision; siteBaseline = site.Input; SelectedSite = site;
        SiteName = site.Input.NameRaw; SiteKind = site.Input.Kind; SiteNote = site.Input.NoteRaw ?? string.Empty; IsEditingSite = true;
        IsEditingLocation = IsEditingSpace = false;
        applying = false;
        OnPropertyChanged(HasDraftChanged);
    }

    private void NewSiteDraft()
    {
        ClearPendingRequests();
        applying = true;
        siteId = Guid.Empty; siteRevision = 0; siteBaseline = new BurialSiteInput(string.Empty, BurialSiteKind.Cemetery);
        SelectedSite = null; SiteName = SiteNote = ChangeReason = string.Empty; SiteKind = BurialSiteKind.Cemetery; IsEditingSite = true;
        IsEditingLocation = IsEditingSpace = false;
        applying = false;
        OnPropertyChanged(HasDraftChanged);
    }

    private void LoadLocationDraft(LocationDetails? location)
    {
        if (location is null) return;
        ClearPublishedMapTargets();
        applying = true;
        locationId = location.Id; locationRevision = location.Revision; locationBaseline = ToInput(location); SelectedLocation = location;
        LocationParent = Scopes.FirstOrDefault(value => value.Id == location.ParentId);
        LocationName = location.NameRaw; LocationKind = location.Kind; LocationCode = location.CodeRaw ?? string.Empty; LocationSortOrderText = location.SortOrder.ToString();
        IsEditingLocation = location.Kind != LocationKind.Root;
        if (location.Kind != LocationKind.Root) IsEditingSite = IsEditingSpace = false;
        applying = false;
        OnPropertyChanged(HasDraftChanged);
    }

    private void NewLocationDraft()
    {
        ClearPendingRequests();
        var parent = SelectedLocation is { } selected ? Scopes.FirstOrDefault(value => value.Id == selected.Id) : Scopes.FirstOrDefault();
        if (parent is null) throw new UseCaseException("VALIDATION_FAILED", "施設を選択してください。");
        applying = true;
        locationId = Guid.Empty; locationRevision = 0; locationBaseline = new LocationInput(SelectedSite!.Id, parent.Id, LocationKind.Area, string.Empty);
        LocationParent = parent; LocationName = LocationCode = ChangeReason = string.Empty; LocationSortOrderText = "0"; LocationKind = LocationKind.Area; IsEditingLocation = true;
        IsEditingSite = IsEditingSpace = false;
        applying = false;
        OnPropertyChanged(HasDraftChanged);
    }

    private void LoadSpaceDraft(BurialSpaceDetails detail, ResolvedSpace resolved)
    {
        ClearPublishedMapTargets();
        applying = true;
        spaceId = detail.Id; spaceRevision = detail.Revision; spaceBaseline = detail.Input; SelectedSpace = detail;
        NumberingScope = Scopes.FirstOrDefault(value => value.Id == detail.Input.NumberingScopeNodeId);
        SpaceCode = detail.Input.CodeRaw; SpaceKind = detail.Input.Kind; UsageStatus = detail.Input.UsageStatus; CheckStatus = detail.Input.CheckStatus;
        CheckReason = detail.Input.CheckReasonRaw ?? string.Empty; RestrictionStatus = detail.Input.RestrictionStatus; RestrictionNote = detail.Input.RestrictionNoteRaw ?? string.Empty; SpaceNote = detail.Input.NoteRaw ?? string.Empty;
        Replace(Rights, resolved.Rights); Replace(Interments, resolved.Interments); SelectedRight = null; SelectedInterment = null;
        RightHousehold = RightHolder = RightContact = IntermentDeceased = null; ContactNote = RightReason = IntermentNote = IntermentReason = string.Empty;
        KnownSince.Load(null); IntermentDate.Load(null); IsEditingSpace = !detail.IsDeleted;
        rightBaseline = new BurialRightInput(detail.Id); intermentBaseline = new IntermentInput(Guid.Empty, detail.Id); editingRight = editingInterment = !detail.IsDeleted;
        IsEditingSite = IsEditingLocation = false;
        applying = false;
        OnPropertyChanged(HasDraftChanged);
    }

    private void NewSpaceDraft()
    {
        ClearPublishedMapTargets();
        ClearPendingRequests();
        var scope = SelectedLocation is { } selected ? Scopes.FirstOrDefault(value => value.Id == selected.Id) : Scopes.FirstOrDefault();
        if (SelectedSite is null || scope is null) throw new UseCaseException("VALIDATION_FAILED", "施設と番号範囲を選択してください。");
        applying = true;
        spaceId = Guid.Empty; spaceRevision = 0; NumberingScope = scope; spaceBaseline = new BurialSpaceInput(SelectedSite.Id, scope.Id, string.Empty, BurialSpaceKind.GravePlot);
        SelectedSpace = null; SpaceCode = CheckReason = RestrictionNote = SpaceNote = ChangeReason = string.Empty; SpaceKind = BurialSpaceKind.GravePlot;
        UsageStatus = UsageStatus.Unknown; CheckStatus = VerificationStatus.Unverified; RestrictionStatus = RestrictionStatus.Unknown; Rights.Clear(); Interments.Clear();
        RightHousehold = RightHolder = RightContact = IntermentDeceased = null; ContactNote = RightReason = IntermentNote = IntermentReason = string.Empty;
        KnownSince.Load(null); IntermentDate.Load(null); rightBaseline = new BurialRightInput(Guid.Empty); intermentBaseline = new IntermentInput(Guid.Empty, Guid.Empty); editingRight = editingInterment = false; IsEditingSpace = true;
        IsEditingSite = IsEditingLocation = false;
        applying = false;
        OnPropertyChanged(HasDraftChanged);
    }

    private void LoadRightDraft(BurialRightDisplay? value)
    {
        applying = true;
        SelectedRight = value;
        if (!CanEditSpace) { applying = false; return; }
        if (value is { } right)
        {
            RightHousehold = right.Details.Input.HouseholdId is { } household ? FindOrAdd(Households, household, right.HouseholdName) : null;
            RightHolder = right.Details.Input.HolderPersonId is { } holder ? FindOrAdd(People, holder, right.HolderName) : null;
            RightContact = right.Details.Input.ContactPersonId is { } contact ? FindOrAdd(People, contact, right.ContactName) : null;
            ContactNote = right.Details.Input.ContactNoteRaw ?? string.Empty; KnownSince.Load(right.Details.Input.KnownSince);
            rightBaseline = right.Details.Input;
        }
        else
        {
            RightHousehold = RightHolder = RightContact = null; ContactNote = RightReason = string.Empty; KnownSince.Load(null);
            rightBaseline = SelectedSpace is { } space ? new BurialRightInput(space.Id) : null;
        }
        editingRight = true;
        applying = false;
    }

    private void LoadIntermentDraft(IntermentDisplay? value)
    {
        applying = true;
        SelectedInterment = value;
        if (!CanEditSpace) { applying = false; return; }
        if (value is { } interment)
        {
            IntermentDeceased = FindOrAdd(Deceased, interment.Details.Input.DeceasedRecordId, interment.DeceasedName);
            IntermentNote = interment.Details.Input.NoteRaw ?? string.Empty; IntermentDate.Load(interment.Details.Input.IntermentDate);
            intermentBaseline = interment.Details.Input;
        }
        else
        {
            IntermentDeceased = null; IntermentNote = IntermentReason = string.Empty; IntermentDate.Load(null);
            intermentBaseline = SelectedSpace is { } space ? new IntermentInput(Guid.Empty, space.Id) : null;
        }
        editingInterment = true;
        applying = false;
    }

    private LocationInput BuildLocationInput()
    {
        var sortOrder = int.TryParse(LocationSortOrderText, out var parsed) ? parsed : int.MinValue;
        return new(SelectedSite?.Id ?? Guid.Empty, LocationParent?.Id ?? Guid.Empty, LocationKind, LocationName, EmptyToNull(LocationCode), sortOrder);
    }
    private BurialSpaceInput BuildSpaceInput() => new(SelectedSite?.Id ?? Guid.Empty, NumberingScope?.Id ?? Guid.Empty, SpaceCode, SpaceKind, UsageStatus, CheckStatus, EmptyToNull(CheckReason), RestrictionStatus, EmptyToNull(RestrictionNote), EmptyToNull(SpaceNote));
    private BurialRightInput BuildRightInput() => new(SelectedSpace?.Id ?? Guid.Empty, RightHousehold?.Id, RightHolder?.Id, RightContact?.Id, EmptyToNull(ContactNote), KnownSince.Build());
    private IntermentInput BuildIntermentInput() => new(IntermentDeceased?.Id ?? Guid.Empty, SelectedSpace?.Id ?? Guid.Empty, IntermentDate.Build(), EmptyToNull(IntermentNote));
    private SaveBurialSite GetSaveSiteRequest(BurialSiteInput input, string? reason)
    {
        if (pendingSite is { } request && (siteId == Guid.Empty || request.SiteId == siteId) && request.ExpectedRevision == siteRevision && request.Input == input && request.Reason == reason) return request;
        if (pendingSite is not null) throw SaveStatusUnknown();
        siteWasSubmitted = false;
        return pendingSite = new(Guid.NewGuid(), siteId == Guid.Empty ? Guid.NewGuid() : siteId, siteRevision, input, reason);
    }
    private SaveLocation GetSaveLocationRequest(LocationInput input, string? reason)
    {
        if (pendingLocation is { } request && (locationId == Guid.Empty || request.LocationId == locationId) && request.ExpectedRevision == locationRevision && request.Input == input && request.Reason == reason) return request;
        if (pendingLocation is not null) throw SaveStatusUnknown();
        locationWasSubmitted = false;
        return pendingLocation = new(Guid.NewGuid(), locationId == Guid.Empty ? Guid.NewGuid() : locationId, locationRevision, input, reason);
    }
    private SaveBurialSpace GetSaveSpaceRequest(BurialSpaceInput input, string? reason)
    {
        if (pendingSpace is { } request && (spaceId == Guid.Empty || request.SpaceId == spaceId) && request.ExpectedRevision == spaceRevision && request.Input == input && request.Reason == reason) return request;
        if (pendingSpace is not null) throw SaveStatusUnknown();
        spaceWasSubmitted = false;
        return pendingSpace = new(Guid.NewGuid(), spaceId == Guid.Empty ? Guid.NewGuid() : spaceId, spaceRevision, input, reason);
    }
    private RecordBurialRight GetRecordRightRequest(BurialRightInput input, Guid? correctsRecordId, long expectedCorrectedRevision, string? reason)
    {
        if (pendingRight is { } request && request.Input == input && request.CorrectsRecordId == correctsRecordId && request.ExpectedCorrectedRevision == expectedCorrectedRevision && request.Reason == reason) return request;
        if (pendingRight is not null) throw SaveStatusUnknown();
        rightWasSubmitted = false;
        return pendingRight = new(Guid.NewGuid(), Guid.NewGuid(), input, correctsRecordId, expectedCorrectedRevision, reason);
    }
    private RecordInterment GetRecordIntermentRequest(IntermentInput input, Guid? correctsRecordId, long expectedCorrectedRevision, string? reason)
    {
        if (pendingInterment is { } request && request.Input == input && request.CorrectsRecordId == correctsRecordId && request.ExpectedCorrectedRevision == expectedCorrectedRevision && request.Reason == reason) return request;
        if (pendingInterment is not null) throw SaveStatusUnknown();
        intermentWasSubmitted = false;
        return pendingInterment = new(Guid.NewGuid(), Guid.NewGuid(), input, correctsRecordId, expectedCorrectedRevision, reason);
    }
    private void ClearPendingRequests() => (pendingSite, pendingLocation, pendingSpace, pendingRight, pendingInterment) = (null, null, null, null, null);
    private static UseCaseException SaveStatusUnknown() => new("SAVE_STATUS_UNKNOWN", "前回の保存結果が未確認です。同じ入力で再試行するか、入力を破棄して保存済みの内容を読み直してください。");
    private static LocationInput ToInput(LocationDetails value) => new(value.BurialSiteId, value.ParentId ?? Guid.Empty, value.Kind, value.NameRaw, value.CodeRaw, value.SortOrder);
    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
    private static BurialReferenceOption FindOrAdd(ObservableCollection<BurialReferenceOption> values, Guid id, string label)
    {
        var result = values.FirstOrDefault(value => value.Id == id);
        if (result is not null) return result;
        result = new(id, label); values.Add(result); return result;
    }
    private static void Replace<T>(ObservableCollection<T> destination, IEnumerable<T> source)
    {
        destination.Clear(); foreach (var item in source) destination.Add(item);
    }

    private void OnDraftChanged()
    {
        if (!applying) OnPropertyChanged(HasDraftChanged);
    }

    protected override void NotifyCommands()
    {
        base.NotifyCommands();
        OpenPublishedMapCommand.NotifyCanExecuteChanged();
        RefreshPublishedMapTargetsCommand.NotifyCanExecuteChanged();
        SearchSpacesCommand.NotifyCanExecuteChanged(); PreviousPageCommand.NotifyCanExecuteChanged(); NextPageCommand.NotifyCanExecuteChanged(); ToggleTrashCommand.NotifyCanExecuteChanged();
        NewSiteCommand.NotifyCanExecuteChanged(); NewLocationCommand.NotifyCanExecuteChanged(); NewSpaceCommand.NotifyCanExecuteChanged();
        ReloadWithConfirmationCommand.NotifyCanExecuteChanged(); DiscardDraftCommand.NotifyCanExecuteChanged();
        SaveSiteCommand.NotifyCanExecuteChanged(); SaveLocationCommand.NotifyCanExecuteChanged(); SaveSpaceCommand.NotifyCanExecuteChanged();
        SearchHouseholdsCommand.NotifyCanExecuteChanged(); SearchPeopleCommand.NotifyCanExecuteChanged(); SearchDeceasedCommand.NotifyCanExecuteChanged();
        RecordRightCommand.NotifyCanExecuteChanged(); CorrectRightCommand.NotifyCanExecuteChanged(); VoidRightCommand.NotifyCanExecuteChanged();
        RecordIntermentCommand.NotifyCanExecuteChanged(); CorrectIntermentCommand.NotifyCanExecuteChanged(); VoidIntermentCommand.NotifyCanExecuteChanged(); SetSpaceDeletedCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(CanAdminChanged); OnPropertyChanged(CanEditSiteChanged); OnPropertyChanged(CanEditLocationChanged); OnPropertyChanged(CanEditLocationParentChanged); OnPropertyChanged(CanEditLocationKindChanged); OnPropertyChanged(CanEditSpaceChanged); OnPropertyChanged(CanEditNumberingScopeChanged);
        OnPropertyChanged(HasDraftChanged); OnPropertyChanged(PageChanged); OnPropertyChanged(HasPreviousPageChanged); OnPropertyChanged(HasNextPageChanged);
    }

    private sealed record ResolvedSpace(IReadOnlyList<BurialRightDisplay> Rights, IReadOnlyList<IntermentDisplay> Interments);
}
