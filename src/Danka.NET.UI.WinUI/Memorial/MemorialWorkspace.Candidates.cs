using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Text;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private MemorialSheet? sheet;
    private MemorialCandidateBatch? batch => sheet?.Batch;
    private IReadOnlyList<MemorialRow> visible = [];
    private MemorialFilter filter = new();
    private readonly Dictionary<Guid, string> candidateDistricts = [];

    private Guid selectedRuleId;
    private string year = DateTime.Today.Year.ToString();
    private Element Candidates()
    {
        if (rules.Count == 0)
            return Empty("年忌の設定が見つかりません。", Btn("OpenRuleSettings", "年忌・忌日の設定を開く", () => SelectSection(Section.Rules)));
        var conditions = Toolbar(
            RuleChoice(),
            Field("CandidateYear", "対象年", year, x => { year = x; ClearResults(); Changed(); }, !Dirty, japanese: false).Width(100),
            Btn("CalculateCandidates", "対象者を表示", () => Run(CalculateAsync), !Dirty && selectedRuleId != Guid.Empty, primary: true),
            Allowed(Permission.ExportLedgerPdf) ? Btn("CandidateYearTable", "年回表を作る…",
                () => SelectSection(Section.Tables, Integer(year, "対象年")),
                !Dirty && NumericInput.TryParse(year, out var target) && target is >= 1 and <= 9999) : null,
            Allowed(Permission.ExportMemorialCsv) ? Btn("ExportMemorialCsv", "確認一覧CSV…",
                () => Run(ct => ExportAsync(MemorialCsvKind.Review, ct)),
                !Dirty && batch is not null && MatchesBatch(batch) && visible.Count > 0) : null,
            Allowed(Permission.ExportMemorialCsv) ? Btn("ExportMailMergeCsv", "宛名差し込みCSV…",
                () => Run(ct => ExportAsync(MemorialCsvKind.MailMerge, ct)),
                !Dirty && batch is not null && MatchesBatch(batch) && visible.Any(row => row.CanMail))
                .ToolTip("確認済みで宛先が一つに決まる方のみ") : null,
            CandidatePdfButton(false), CandidatePdfButton(true));
        if (batch is null)
            return ListArea(conditions, Empty("対象年を入力し、「対象者を表示」を押してください。"));

        var summary = $"対象者 {batch.Candidates.Count}件　{MemorialText.Unresolved} {batch.UnresolvedRecords.Count}件";
        var toolbar = VStack(8, conditions, Toolbar(
            Search("CandidateSearch", filter.Search, x => FilterCandidates(filter with { Search = x }), "俗名・戒名（法名）・世帯・年忌"),
            Switcher("CandidateFilter", ["すべて", "要確認", MemorialText.Unresolved, "確認済み"], (int)filter.Review,
                i => FilterCandidates(filter with { Review = (MemorialReview)i })),
            Choice("CandidateDistrict", "地区", (Guid[])[Guid.Empty, ..candidateDistricts.Keys], filter.DistrictId ?? Guid.Empty,
                id => id == Guid.Empty ? "すべての地区" : candidateDistricts[id],
                id => FilterCandidates(filter with { DistrictId = id == Guid.Empty ? null : id })).Width(160),
            Label(summary, 12)));
        if (visible.Count == 0) return ListArea(toolbar, Empty(sheet!.Rows.Count == 0 ? "この年の対象者はいません。" : "条件に合う記録がありません。"));
        return ListArea(toolbar, Table("MemorialCandidatesGrid", visible, row => row.Key, Inspect,
            ("確認", 158, row => CandidateBadge(row)),
            ("俗名", 140, row => row.Name),
            ("戒名・法名", 144, row => row.Dharma),
            ("年忌", 112, row => row.Label),
            (MemorialText.DueDateHeader, 148, row => row.Due),
            ("該当理由", 176, row => row.Calculation),
            ("要確認事項", 280, row => row.Reasons),
            ("関連世帯", 196, row => row.Families)));
    }

    private void FilterCandidates(MemorialFilter conditions)
    {
        if (Busy || sheet is null) return;
        filter = conditions;
        visible = sheet.Select(filter);
        Changed();
    }

    private static StatusCell CandidateBadge(MemorialRow row)
    {
        var text = DisplayText.Of(row.State);
        return new(text, row.State != MemorialReview.Confirmed, "CandidateStatus" + row.Key, $"{text}　{NamePairText.Format(row.Name, row.Dharma)}の過去帳を開く",
            row.Reasons.Length > 0 ? row.Reasons : "過去帳を開く");
    }

    private void Inspect(MemorialRow row)
    {
        if (current?.Id != row.Id) Navigate(ct => OpenDeceasedAsync(row.Id, ct));
    }

    private void ClearResults()
    {
        sheet = null;
        visible = [];
        candidateDistricts.Clear();
        filter = new();
    }

    private bool MatchesBatch(MemorialCandidateBatch result) =>
        result.RuleSetId == selectedRuleId && NumericInput.TryParse(year, out var value) && result.TargetYear == value
        && rules.Any(rule => rule.Id == result.RuleSetId && rule.Snapshot.Version == result.RuleVersion && rule.Snapshot.Status == RuleSetStatus.Confirmed);

    private async Task CalculateAsync(CancellationToken ct)
    {
        var rule = rules.FirstOrDefault(r => r.Id == selectedRuleId && r.Snapshot.Status == RuleSetStatus.Confirmed)
            ?? throw new UseCaseException("RULE_REQUIRED", "年忌の設定を選んでください。");
        var target = Integer(year, "対象年");
        if (target < rule.Snapshot.EffectiveFromTargetYear || target > (rule.Snapshot.EffectiveToTargetYear ?? 9999))
            throw new UseCaseException("YEAR_OUT_OF_RANGE", "選んだ年忌の設定が有効な範囲で対象年を入力してください。");

        ClearResults();
        var request = new PrepareMemorialSheet(target, rule.Id);
        var result = await Send(Permission.Read, (bus, token) => bus.SendAsync(request, token), ct);
        if (section != Section.Candidates || !MatchesBatch(result.Batch)) return;
        foreach (var home in result.Rows.SelectMany(row => row.Households))
            if (home.DistrictId is { } district) candidateDistricts[district] = home.District ?? "地区名不明";
        sheet = result;
        visible = result.Rows;
    }

    private async Task ExportAsync(MemorialCsvKind kind, CancellationToken ct)
    {
        var snapshot = sheet;
        var conditions = filter;
        if (snapshot is null || !MatchesBatch(snapshot.Batch) || Dirty) throw Recalculate();
        var result = snapshot.Batch;
        var mailing = kind == MemorialCsvKind.MailMerge;
        var count = mailing ? visible.Count(row => row.CanMail) : visible.Count;
        var title = mailing ? "宛名差し込み" : "確認一覧";
        var scope = mailing ? $"表示中のうち、確認済みで宛先が一つに決まる{count}件" : $"表示中の{count}件";
        var confirmed = await Runtime.Interaction.ConfirmAsync("個人情報を含むCSVを保存",
            $"{scope}の氏名・住所・電話番号・戒名・法名を含む{title}を暗号化せずに保存します。保存先を確認してください。", ct);
        EnsureActive(ct);
        if (!confirmed) return;
        var path = await Runtime.Files.ChooseOutputPathAsync($"年忌{title}-{result.TargetYear}", ".csv", ct);
        EnsureActive(ct);
        if (path is null) return;
        if (!ReferenceEquals(sheet, snapshot) || filter != conditions || !MatchesBatch(result) || Dirty) throw Recalculate();
        var request = new ExportMemorialCsv(result.RuleSetId, result.TargetYear, result.InputContentSequence, path, true, kind, conditions, snapshot);
        var saved = await Send(Permission.ExportMemorialCsv, (bus, token) => bus.SendAsync(request, token), ct);
        Status = $"{title}を{saved.CandidateRows + saved.UnresolvedRows}件保存しました。";
        await Runtime.Files.OfferOutputActionsAsync(path, ct);

        static UseCaseException Recalculate() => new("MEMORIAL_CALCULATION_REQUIRED", "現在の条件でもう一度「対象者を表示」を押してください。");
    }
}
