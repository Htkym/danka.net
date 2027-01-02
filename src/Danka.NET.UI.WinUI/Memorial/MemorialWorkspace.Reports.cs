using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Tables;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace
{
    private static UseCaseException TableChanged() =>
        new("REPORT_SOURCE_CHANGED", "出力する記録が変わりました。内容を確認してもう一度お試しください。");

    private void OutputTable(bool print)
    {
        if (!CanOutputTable || tableDraft is not { } draft || tablePreview is not { } preview) return;
        Run(async ct =>
        {
            if (!CanOutputTable || !ReferenceEquals(tablePreview, preview)) throw TableChanged();
            var image = tableSheet!.Value.Image;
            tablePreview = null;
            bool Current() => Active && tableDraft?.Id == draft.Id && tableSheet?.Image == image &&
                readingTable is null && rendering is null && !waitingForComposition;
            void CheckTarget()
            {
                EnsureActive(ct);
                if (!Current()) throw TableChanged();
            }

            try
            {
                await Send(Permission.ExportLedgerPdf, (bus, token) => bus.SendAsync(new VerifyTablePreview(preview), token), ct);
                CheckTarget();
                if (preview.Warnings.Count > 0)
                {
                    if (!await Runtime.Interaction.ConfirmAsync("書体と出力内容の確認", string.Join("\n", preview.Warnings), ct)) return;
                    CheckTarget();
                }
                var title = draft.BuiltInKey == "nenkaibyou" ? "年回表" : "表";
                var description = $"「{draft.NameRaw}」　{preview.RowCount:N0}件";
                if (print)
                {
                    await Runtime.Files.PrintPdfAsync(description, (job, token) => ReportPrinter.PrintAsync(job, preview.PdfBytes, token),
                        ct, async () =>
                        {
                            CheckTarget();
                            await Send(Permission.ExportLedgerPdf, (bus, token) => bus.SendAsync(new VerifyTablePreview(preview), token), ct);
                            CheckTarget();
                        });
                    return;
                }
                var path = await Runtime.Files.ChooseOutputPathAsync($"{title}-{tableYear}.pdf", ".pdf", ct);
                CheckTarget();
                if (string.IsNullOrWhiteSpace(path)) return;
                var confirmed = await Runtime.Interaction.ConfirmAsync("個人情報を含む表をPDFに保存",
                    $"{description}\n暗号化されないため、保存先と渡す相手をご確認ください。\n{path}", ct);
                CheckTarget();
                if (!confirmed) return;
                var export = new ExportTablePdf(preview, path, PersonalDataExportConfirmed: true);
                var result = await Send(Permission.ExportLedgerPdf, (bus, token) => bus.SendAsync(export, token), ct);
                CheckTarget();
                Status = $"{title}を保存しました（{result.RowCount:N0}件）。";
                await Runtime.Files.OfferOutputActionsAsync(path, ct);
            }
            catch (UseCaseException error) when (error.Code == "REPORT_SOURCE_CHANGED" && Current())
            {
                RefreshTable(reset: false);
                throw;
            }
            finally
            {
                if (Current()) tablePreview = preview;
                else preview.Dispose();
            }
        });
    }

    private Element? RegisterPdfButton(bool vertical)
    {
        if (trash || !Allowed(Permission.ExportLedgerPdf)) return null;
        var label = vertical ? "過去帳PDF（縦書き）" : "過去帳PDF（横書き）";
        return Btn(vertical ? "ExportVerticalRegister" : "ExportRegister", label + "…", () => Run(ct =>
        {
            var snapshot = records;
            var report = new ReportSelection.Register(vertical, snapshot.Select(row => (row.Id, row.Revision)).ToArray());
            return ExportReportAsync(report, vertical ? "縦書き過去帳" : "横書き過去帳",
                $"表示中の{snapshot.Count:N0}件の没年月日・戒名・法名・俗名・年齢を出力します。",
                () => section == Section.Register && !trash && ReferenceEquals(snapshot, records), ct);
        }), !Dirty && records.Count > 0);
    }

    private Element? CandidatePdfButton(bool addresses)
    {
        if (!Allowed(Permission.ExportLedgerPdf)) return null;
        return Btn(addresses ? "ExportAddressLabels" : "ExportMemorialPdf", addresses ? "宛名はがきPDF…" : "対象者一覧PDF…", () => Run(ct =>
        {
            var result = batch;
            var snapshot = visible;
            if (result is null || !MatchesBatch(result)) return Task.CompletedTask;
            var rows = snapshot.Where(row => !addresses || row.CanMail)
                .Select(row => (row.Id, row.Item)).ToArray();
            var report = new ReportSelection.Memorial(result.RuleSetId, result.TargetYear, result.InputContentSequence, rows, addresses);
            var description = addresses
                ? $"確認済みで宛先が一つに決まる{rows.Length:N0}件について、代表者の宛名と住所を1世帯1枚で出力します。無地のはがき用（100 × 148 mm）です。"
                : $"表示中の{rows.Length:N0}件の氏名・戒名・法名・年忌・関連世帯と要確認事項を出力します。";
            return ExportReportAsync(report, addresses ? "宛名はがき" : MemorialText.ListTitle, description,
                () => section == Section.Candidates && ReferenceEquals(snapshot, visible) && ReferenceEquals(batch, result) && MatchesBatch(result), ct);
        }), !Dirty && batch is not null && MatchesBatch(batch) && visible.Any(row => !addresses || row.CanMail));
    }
}
