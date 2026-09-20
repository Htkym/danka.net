using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Danka.NET.Application.Common;
using Danka.NET.Application.Generated;
using Danka.NET.Application.Export;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Memorial;
using Zen.Mvvm;

namespace Danka.NET.Presentation.Memorial;

[ViewModel]
public sealed partial class MemorialEditor : WorkspaceEditor
{
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanCalculateChanged = new(nameof(CanCalculate));
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanConfirmRuleChanged = new(nameof(CanConfirmRule));
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanEditDraftChanged = new(nameof(CanEditDraft));
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanEditRuleIdentityChanged = new(nameof(CanEditRuleIdentity));
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanEnterReasonChanged = new(nameof(CanEnterReason));
    private static readonly System.ComponentModel.PropertyChangedEventArgs CanRetireRuleChanged = new(nameof(CanRetireRule));
    private static readonly System.ComponentModel.PropertyChangedEventArgs HasDraftChanged = new(nameof(HasDraft));
    private static readonly System.ComponentModel.PropertyChangedEventArgs IsDraftEditableChanged = new(nameof(IsDraftEditable));
    private Guid draftId;
    private long draftRevision;
    private MemorialRuleDetails? draftBaseline;
    private SaveMemorialRule? pendingSave;
    private SetMemorialRuleStatus? pendingStatus;
    private bool isNewVersion;
    private readonly IWorkspaceFileInteraction files;
    private MemorialCandidateBatch? calculatedBatch;
    private static readonly PropertyChangedEventArgs CanExportCsvChanged = new(nameof(CanExportCsv));

    public MemorialEditor(IZendiator application, IAuthenticationSession session, IDispatcher dispatcher, IWorkspaceInteraction interaction, IWorkspaceFileInteraction files)
        : base(application, session, dispatcher, interaction)
    {
        this.files = files;
        RuleSetCode = NameRaw = Reason = string.Empty;
        CandidateConditions = string.Empty;
        RuleItems.CollectionChanged += OnRuleItemsChanged;
    }

    public override string Title => "年忌";
    protected override Permission WritePermission => Permission.ConfirmMemorialRules;
    public ObservableCollection<MemorialRuleDetails> Rules { get; } = [];
    public ObservableCollection<MemorialRuleItemEditor> RuleItems { get; } = [];
    public ObservableCollection<MemorialCandidate> Candidates { get; } = [];
    public ObservableCollection<MemorialUnresolvedDisplay> UnresolvedRecords { get; } = [];

    [Observable]
    [Notify(nameof(IsDraftEditable))]
    [Notify(nameof(CanEditDraft))]
    [Notify(nameof(CanEditRuleIdentity))]
    [Notify(nameof(CanEnterReason))]
    [Notify(nameof(CanConfirmRule))]
    [Notify(nameof(CanRetireRule))]
    [Notify(nameof(CanCalculate))]
    [Notify(nameof(CanExportCsv))]
    public partial MemorialRuleDetails? SelectedRule { get; private set; }
    [Observable]
    [Notify(nameof(HasDraft))]
    [Notify(nameof(CanConfirmRule))]
    public partial string RuleSetCode { get; set; }
    [Observable]
    [Notify(nameof(HasDraft))]
    [Notify(nameof(CanConfirmRule))]
    public partial int Version { get; set; }
    [Observable]
    [Notify(nameof(HasDraft))]
    [Notify(nameof(CanConfirmRule))]
    public partial string NameRaw { get; set; }
    [Observable]
    [Notify(nameof(HasDraft))]
    [Notify(nameof(CanConfirmRule))]
    public partial int EffectiveFromTargetYear { get; set; }
    [Observable]
    [Notify(nameof(HasDraft))]
    [Notify(nameof(CanConfirmRule))]
    public partial int? EffectiveToTargetYear { get; set; }
    [Observable]
    [Notify(nameof(HasDraft))]
    [Notify(nameof(CanConfirmRule))]
    public partial int LeapDayPolicyIndex { get; set; }
    [Observable]
    [Notify(nameof(HasDraft))]
    [Notify(nameof(CanConfirmRule))]
    [Notify(nameof(CanRetireRule))]
    public partial string Reason { get; set; }
    [Observable]
    [Notify(nameof(CanCalculate))]
    [Notify(nameof(CanExportCsv))]
    public partial int TargetYear { get; set; }
    [Observable] public partial string CandidateConditions { get; private set; }
    [Observable] public partial bool IsApplyingRules { get; private set; }

    public bool IsDraftEditable => draftId != Guid.Empty && (SelectedRule is null || SelectedRule.Snapshot.Status == RuleSetStatus.Draft);
    public bool CanEditDraft => CanWrite && IsDraftEditable;
    public bool CanEditRuleIdentity => CanWrite && draftId != Guid.Empty && SelectedRule is null;
    public bool CanEnterReason => CanWrite && SelectedRule?.Snapshot.Status is RuleSetStatus.Draft or RuleSetStatus.Confirmed;
    public bool CanConfirmRule => CanWrite && SelectedRule?.Snapshot.Status == RuleSetStatus.Draft && !HasUnsavedRuleContent() && !string.IsNullOrWhiteSpace(Reason);
    public bool CanRetireRule => CanWrite && SelectedRule?.Snapshot.Status == RuleSetStatus.Confirmed && !string.IsNullOrWhiteSpace(Reason);
    public bool CanCalculate => CanRead && SelectedRule?.Snapshot.Status == RuleSetStatus.Confirmed && TargetYear is > 0 and <= 9999;
    public bool CanExportCsv => CanRead && Session.Current is { } user && RolePermissions.Allows(user.Role, Permission.ExportMemorialCsv)
        && calculatedBatch is { } batch && MatchesCalculation(batch);
    public override bool HasDraft => HasDraftContent();

    protected override async Task RefreshCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        var rules = await Application.SendAsync(new GetMemorialRules(), cancellationToken);
        Apply(lease, () => ReplaceRules(rules));
        Apply(lease, () => StatusText = rules.Count == 0 ? "年忌規則はまだ登録されていません。" : $"年忌規則を{rules.Count}件表示しています。");
    }

    protected override async Task SaveCoreAsync(SessionLease lease, CancellationToken cancellationToken)
    {
        if (!IsDraftEditable || draftId == Guid.Empty)
            throw new UseCaseException("MEMORIAL_RULE_READ_ONLY", "確定済みまたは廃止済みの規則は編集できません。新版を作成してください。");

        var request = GetSaveRequest();
        var saved = await Application.SendAsync(request, cancellationToken);
        var rules = await Application.SendAsync(new GetMemorialRules(), cancellationToken);
        var exact = rules.SingleOrDefault(rule => rule.Id == saved.Id)
            ?? throw new UseCaseException("MEMORIAL_RULE_NOT_VISIBLE", "保存した年忌規則を確認できませんでした。入力を保持したまま、もう一度お試しください。");

        Apply(lease, () =>
        {
            ReplaceRules(rules);
            LoadDraft(exact);
            StatusText = "年忌規則を保存しました。";
        });
    }

    [Command]
    public async Task NewRuleAsync(CancellationToken cancellationToken = default)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(WritePermission, (lease, _) =>
        {
            Apply(lease, () => LoadNewDraft(null));
            return Task.CompletedTask;
        }, cancellationToken);
    }

    [Command]
    public async Task NewVersionAsync(CancellationToken cancellationToken = default)
    {
        var original = SelectedRule ?? throw new UseCaseException("MEMORIAL_RULE_REQUIRED", "新版を作成する規則を選択してください。");
        if (!await CanLeaveAsync(cancellationToken)) return;
        var selected = SelectedRule is { } refreshed && refreshed.Id == original.Id
            ? refreshed
            : Rules.SingleOrDefault(rule => rule.Id == original.Id) ?? original;
        await RunAsync(WritePermission, (lease, _) =>
        {
            Apply(lease, () => LoadNewDraft(selected));
            return Task.CompletedTask;
        }, cancellationToken);
    }

    [Command]
    public async Task CancelRuleEditAsync(CancellationToken cancellationToken = default)
    {
        if (!await CanLeaveAsync(cancellationToken)) return;
        await RunAsync(Permission.Read, (lease, _) =>
        {
            Apply(lease, ClearDraft);
            return Task.CompletedTask;
        }, cancellationToken);
    }

    public async Task<bool> SelectRuleAsync(MemorialRuleDetails? rule, CancellationToken cancellationToken = default)
    {
        if (ReferenceEquals(rule, SelectedRule)) return true;
        if (!await CanLeaveAsync(cancellationToken)) return false;
        var selected = rule is null ? null : Rules.SingleOrDefault(value => value.Id == rule.Id) ?? rule;
        await RunAsync(Permission.Read, (lease, _) =>
        {
            Apply(lease, () => LoadDraft(selected));
            return Task.CompletedTask;
        }, cancellationToken);
        return true;
    }

    [Command]
    public Task AddRuleItemAsync(CancellationToken cancellationToken = default) => RunAsync(WritePermission, (lease, _) =>
    {
        if (!IsDraftEditable) throw new UseCaseException("MEMORIAL_RULE_READ_ONLY", "新版を作成してから項目を編集してください。");
        Apply(lease, () => RuleItems.Add(new MemorialRuleItemEditor(Guid.NewGuid(), string.Empty, string.Empty, 1, RuleItems.Count, true)));
        return Task.CompletedTask;
    }, cancellationToken);

    public Task RemoveRuleItemAsync(MemorialRuleItemEditor? item, CancellationToken cancellationToken = default) => RunAsync(WritePermission, (lease, _) =>
    {
        if (!IsDraftEditable || item is null) return Task.CompletedTask;
        Apply(lease, () => RuleItems.Remove(item));
        return Task.CompletedTask;
    }, cancellationToken);

    [Command]
    public async Task ConfirmRuleAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedRule ?? throw new UseCaseException("MEMORIAL_RULE_REQUIRED", "確定する規則を選択してください。");
        if (!await Interaction.ConfirmAsync("年忌規則を確定", $"「{selected.NameRaw}」の第{selected.Snapshot.Version}版を確定します。", cancellationToken)) return;
        await SetRuleStatusAsync(selected, RuleSetStatus.Confirmed, "確定", cancellationToken);
    }

    [Command]
    public async Task RetireRuleAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedRule ?? throw new UseCaseException("MEMORIAL_RULE_REQUIRED", "廃止する規則を選択してください。");
        if (!await Interaction.ConfirmAsync("年忌規則を廃止", $"「{selected.NameRaw}」の第{selected.Snapshot.Version}版を廃止します。", cancellationToken)) return;
        await SetRuleStatusAsync(selected, RuleSetStatus.Retired, "廃止", cancellationToken);
    }

    [Command]
    public Task CalculateCandidatesAsync(CancellationToken cancellationToken = default) => RunAsync(Permission.Read, async (lease, token) =>
    {
        var rule = SelectedRule;
        if (rule?.Snapshot.Status != RuleSetStatus.Confirmed || TargetYear is < 1 or > 9999)
            throw new UseCaseException("MEMORIAL_CALCULATION_INPUT_INVALID", "確定済みの規則と対象年を選択してください。");

        Apply(lease, ClearCandidates);
        var batch = await Application.SendAsync(new CalculateMemorialCandidates(TargetYear, rule.Id), token);
        var unresolved = new List<MemorialUnresolvedDisplay>();
        foreach (var record in batch.UnresolvedRecords.Take(100))
        {
            var deceased = await Application.SendAsync(new GetDeceased(record.DeceasedRecordId), token);
            unresolved.Add(new MemorialUnresolvedDisplay(deceased?.Input.SecularNameRaw ?? "名称不明", ToJapaneseReasons(record.Reasons)));
        }

        Apply(lease, () =>
        {
            calculatedBatch = batch;
            foreach (var candidate in batch.Candidates.Take(100)) Candidates.Add(candidate);
            foreach (var record in unresolved) UnresolvedRecords.Add(record);
            CandidateConditions = $"規則版: {batch.RuleVersion} / 入力内容連番: {batch.InputContentSequence}";
            StatusText = batch.Candidates.Count > 100 || batch.UnresolvedRecords.Count > 100
                ? "候補と算定不能一覧は各100件まで表示しています。CSVには全件を出力します。"
                : $"候補{batch.Candidates.Count}件、算定不能{batch.UnresolvedRecords.Count}件を表示しています。";
        });
    }, cancellationToken);

    [Command]
    public Task ExportCsvAsync(CancellationToken cancellationToken = default) => RunAsync(Permission.ExportMemorialCsv, async (lease, token) =>
    {
        var batch = calculatedBatch;
        if (batch is null || !MatchesCalculation(batch)) throw new UseCaseException("MEMORIAL_CALCULATION_REQUIRED", "現在の規則と対象年で再計算してからCSVを保存してください。");
        if (!await Interaction.ConfirmAsync("個人情報を含むCSVの保存", "氏名・法名・関連世帯などを暗号化しないCSVに出力します。保存先と持ち出しの範囲を確認してください。", token)) return;
        Session.EnsureCurrent(lease);
        var destination = await files.ChooseOutputPathAsync($"年忌候補-{batch.TargetYear}", ".csv", token);
        if (destination is null) return;
        if (!ReferenceEquals(calculatedBatch, batch) || !MatchesCalculation(batch))
            throw new UseCaseException("MEMORIAL_CALCULATION_REQUIRED", "算定条件が変更されています。再計算してください。");
        var result = await Application.SendAsync(new ExportMemorialCsv(batch.RuleSetId, batch.TargetYear, batch.InputContentSequence, destination, true), token);
        Apply(lease, () => StatusText = $"候補{result.CandidateRows}件、算定不能{result.UnresolvedRows}件をCSVに保存しました。");
    }, cancellationToken);

    private bool MatchesCalculation(MemorialCandidateBatch batch) => SelectedRule is { } rule && rule.Id == batch.RuleSetId
        && rule.Snapshot.Status == RuleSetStatus.Confirmed && rule.Snapshot.Version == batch.RuleVersion && TargetYear == batch.TargetYear;

    protected override void ClearDraft()
    {
        SelectedRule = null;
        draftId = Guid.Empty;
        draftRevision = 0;
        draftBaseline = null;
        pendingSave = null;
        pendingStatus = null;
        isNewVersion = false;
        RuleSetCode = NameRaw = Reason = string.Empty;
        Version = EffectiveFromTargetYear = TargetYear = LeapDayPolicyIndex = 0;
        EffectiveToTargetYear = null;
        RuleItems.Clear();
        ClearCandidates();
        NotifyEditorState();
    }

    protected override void ClearPrivateLists()
    {
        Rules.Clear();
        ClearCandidates();
    }

    private async Task SetRuleStatusAsync(MemorialRuleDetails selected, RuleSetStatus status, string action, CancellationToken cancellationToken)
    {
        await RunAsync(WritePermission, async (lease, token) =>
        {
            if (SelectedRule?.Id != selected.Id || SelectedRule.Revision != selected.Revision || SelectedRule.Snapshot.Status == status)
                throw new UseCaseException("MEMORIAL_RULE_CHANGED", "選択した年忌規則が変更されています。更新してください。");
            if (string.IsNullOrWhiteSpace(Reason))
                throw new UseCaseException("MEMORIAL_RULE_REASON_REQUIRED", $"{action}理由を入力してください。");
            if (HasUnsavedRuleContent())
                throw new UseCaseException("MEMORIAL_RULE_SAVE_REQUIRED", "規則の変更を保存してから確定または廃止してください。");

            var request = GetStatusRequest(selected, status);
            var saved = await Application.SendAsync(request, token);
            var rules = await Application.SendAsync(new GetMemorialRules(), token);
            var exact = rules.SingleOrDefault(rule => rule.Id == saved.Id)
                ?? throw new UseCaseException("MEMORIAL_RULE_NOT_VISIBLE", "更新した年忌規則を確認できませんでした。入力を保持したまま、もう一度お試しください。");
            Apply(lease, () =>
            {
                ReplaceRules(rules);
                LoadDraft(exact);
                StatusText = $"年忌規則を{action}しました。";
            });
        }, cancellationToken);
    }

    private void LoadNewDraft(MemorialRuleDetails? source)
    {
        ClearDraft();
        draftId = Guid.NewGuid();
        Version = source is null ? 1 : source.Snapshot.Version + 1;
        NotifyEditorState();
        if (source is null) return;

        isNewVersion = true;
        RuleSetCode = source.RuleSetCode;
        NameRaw = source.NameRaw;
        EffectiveFromTargetYear = source.Snapshot.EffectiveFromTargetYear;
        EffectiveToTargetYear = source.Snapshot.EffectiveToTargetYear;
        LeapDayPolicyIndex = ToPolicyIndex(source.Snapshot.LeapDayPolicy);
        foreach (var item in source.Snapshot.Items)
            RuleItems.Add(new MemorialRuleItemEditor(Guid.NewGuid(), item.ItemCode, item.Label, item.YearOffset, item.SortOrder, item.IsEnabled));
    }

    private void LoadDraft(MemorialRuleDetails? rule)
    {
        ClearDraft();
        if (rule is null) return;

        SelectedRule = rule;
        draftId = rule.Id;
        draftRevision = rule.Revision;
        draftBaseline = rule;
        RuleSetCode = rule.RuleSetCode;
        Version = rule.Snapshot.Version;
        NameRaw = rule.NameRaw;
        EffectiveFromTargetYear = rule.Snapshot.EffectiveFromTargetYear;
        EffectiveToTargetYear = rule.Snapshot.EffectiveToTargetYear;
        LeapDayPolicyIndex = ToPolicyIndex(rule.Snapshot.LeapDayPolicy);
        foreach (var item in rule.Snapshot.Items)
            RuleItems.Add(new MemorialRuleItemEditor(item.Id, item.ItemCode, item.Label, item.YearOffset, item.SortOrder, item.IsEnabled));
        NotifyEditorState();
    }

    private SaveMemorialRule GetSaveRequest()
    {
        var items = RuleItems.Select(item => item.ToSnapshot()).ToArray();
        var policy = FromPolicyIndex(LeapDayPolicyIndex);
        if (pendingSave is { } request && request.RuleSetId == draftId && request.ExpectedRevision == draftRevision
            && request.RuleSetCode == RuleSetCode && request.Version == Version && request.NameRaw == NameRaw
            && request.EffectiveFromTargetYear == EffectiveFromTargetYear && request.EffectiveToTargetYear == EffectiveToTargetYear
            && request.LeapDayPolicy == policy && request.Reason == EmptyToNull(Reason) && ItemsEqual(request.Items, items)) return request;
        return pendingSave = new SaveMemorialRule(Guid.NewGuid(), draftId, draftRevision, RuleSetCode, Version, NameRaw,
            EffectiveFromTargetYear, EffectiveToTargetYear, policy, items, EmptyToNull(Reason));
    }

    private SetMemorialRuleStatus GetStatusRequest(MemorialRuleDetails selected, RuleSetStatus status)
    {
        if (pendingStatus is { } request && request.RuleSetId == selected.Id && request.ExpectedRevision == selected.Revision
            && request.Status == status && request.Reason == Reason) return request;
        return pendingStatus = new SetMemorialRuleStatus(Guid.NewGuid(), selected.Id, selected.Revision, status, Reason);
    }

    private bool HasDraftContent()
    {
        return HasUnsavedRuleContent() || !string.IsNullOrWhiteSpace(Reason);
    }

    private bool HasUnsavedRuleContent()
    {
        if (draftId == Guid.Empty) return false;
        var items = RuleItems.Select(item => item.ToSnapshot()).ToArray();
        if (draftBaseline is null)
            return isNewVersion || !string.IsNullOrWhiteSpace(RuleSetCode) || !string.IsNullOrWhiteSpace(NameRaw) || Version != 1
                || EffectiveFromTargetYear != 0 || EffectiveToTargetYear.HasValue || LeapDayPolicyIndex != 0 || items.Length != 0;

        var snapshot = draftBaseline.Snapshot;
        return RuleSetCode != draftBaseline.RuleSetCode || Version != snapshot.Version || NameRaw != draftBaseline.NameRaw
            || EffectiveFromTargetYear != snapshot.EffectiveFromTargetYear || EffectiveToTargetYear != snapshot.EffectiveToTargetYear
            || LeapDayPolicyIndex != ToPolicyIndex(snapshot.LeapDayPolicy) || !ItemsEqual(snapshot.Items, items);
    }

    private void ReplaceRules(IReadOnlyList<MemorialRuleDetails> rules)
    {
        IsApplyingRules = true;
        try
        {
            Rules.Clear();
            foreach (var rule in rules) Rules.Add(rule);
        }
        finally { IsApplyingRules = false; }
    }

    private void ClearCandidates()
    {
        calculatedBatch = null;
        Candidates.Clear();
        UnresolvedRecords.Clear();
        CandidateConditions = string.Empty;
        OnPropertyChanged(CanExportCsvChanged);
    }

    protected override void NotifyCommands()
    {
        base.NotifyCommands();
        NotifyEditorState();
    }

    private void NotifyEditorState()
    {
        OnPropertyChanged(HasDraftChanged); OnPropertyChanged(IsDraftEditableChanged); OnPropertyChanged(CanEditDraftChanged);
        OnPropertyChanged(CanEditRuleIdentityChanged); OnPropertyChanged(CanEnterReasonChanged);
        OnPropertyChanged(CanConfirmRuleChanged); OnPropertyChanged(CanRetireRuleChanged); OnPropertyChanged(CanCalculateChanged);
        OnPropertyChanged(CanExportCsvChanged);
    }

    private void OnRuleItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (MemorialRuleItemEditor item in e.OldItems) item.PropertyChanged -= OnRuleItemPropertyChanged;
        if (e.NewItems is not null)
            foreach (MemorialRuleItemEditor item in e.NewItems) item.PropertyChanged += OnRuleItemPropertyChanged;
        NotifyCommands();
    }

    private void OnRuleItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        NotifyCommands();
    }

    private static bool ItemsEqual(IReadOnlyList<MemorialRuleItemSnapshot> left, IReadOnlyList<MemorialRuleItemSnapshot> right) =>
        left.Count == right.Count && left.Zip(right).All(pair => pair.First == pair.Second);

    private static int ToPolicyIndex(LeapDayPolicy policy) => policy switch
    {
        LeapDayPolicy.NeedsReview => 0,
        LeapDayPolicy.February28 => 1,
        LeapDayPolicy.March01 => 2,
        _ => 0
    };

    private static LeapDayPolicy FromPolicyIndex(int index) => index switch
    {
        1 => LeapDayPolicy.February28,
        2 => LeapDayPolicy.March01,
        _ => LeapDayPolicy.NeedsReview
    };

    private static string ToJapaneseReasons(IReadOnlyList<string> reasons) => string.Join("、", reasons.Select(reason => reason switch
    {
        "DeathYearUnknown" => "没年が不明です",
        "DeathDateNotConfirmed" => "没年月日の確認が必要です",
        "DeathDateInvalid" => "没年月日を確認してください",
        "DeathDateYearOnly" => "没年のみのため具体日が不詳です",
        "DeathDateYearMonthOnly" => "没年月のみのため具体日が不詳です",
        "LeapDayAdjustmentRequired" => "閏日の扱いを確認してください",
        "CalculatedTargetYearOutOfRange" => "算定対象年の範囲外です",
        _ => "確認が必要です"
    }));

    private static string? EmptyToNull(string value) => value.Length == 0 ? null : value;
}
