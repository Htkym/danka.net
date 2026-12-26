using Danka.NET.Application.Export;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private Element? RegisterPdfButton(bool vertical)
    {
        if (trash || !Allowed(Permission.ExportLedgerPdf)) return null;
        var label = vertical ? "過去帳PDF（縦書き）" : "過去帳PDF（横書き）";
        return Btn(vertical ? "ExportVerticalRegister" : "ExportRegister", label + "…", () => Run(ct =>
        {
            var snapshot = records;
            var report = new ReportSelection.Register(vertical, snapshot.Select(row => (row.Id, row.Revision)).ToArray());
            return ExportReportAsync(report, vertical ? "縦書き過去帳" : "横書き過去帳",
                $"表示中の{snapshot.Count:N0}件の没年月日・法名・俗名・年齢を出力します。",
                () => section == Section.Register && !trash && ReferenceEquals(snapshot, records), ct);
        }), !Dirty && records.Count > 0);
    }

    private Element? CandidatePdfButton(bool addresses)
    {
        if (!Allowed(Permission.ExportLedgerPdf)) return null;
        return Btn(addresses ? "ExportAddressLabels" : "ExportMemorialPdf", addresses ? "宛名はがきPDF…" : "一覧PDF…", () => Run(ct =>
        {
            var result = batch;
            var snapshot = visible;
            if (result is null || !MatchesBatch(result)) return Task.CompletedTask;
            var rows = snapshot.Where(row => !addresses || row.Item is not null && row.Reasons.Length == 0)
                .Select(row => (row.Id, row.Item)).ToArray();
            var report = new ReportSelection.Memorial(result.RuleSetId, result.TargetYear, result.InputContentSequence, rows, addresses);
            var description = addresses
                ? $"表示中のうち要確認事項のない候補{rows.Length:N0}件について、代表者の宛名と住所を1世帯1枚で出力します。無地のはがき用（100 × 148 mm）です。"
                : $"表示中の{rows.Length:N0}件の氏名・法名・年忌・関連世帯と要確認事項を出力します。";
            return ExportReportAsync(report, addresses ? "宛名はがき" : "年忌候補一覧", description,
                () => section == Section.Candidates && ReferenceEquals(snapshot, visible) && ReferenceEquals(batch, result) && MatchesBatch(result), ct);
        }), !Dirty && batch is not null && MatchesBatch(batch) && visible.Any(row => !addresses || row.Item is not null && row.Reasons.Length == 0));
    }
}
