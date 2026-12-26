using Danka.NET.Application.Common;
using Danka.NET.Application.Export;

namespace Danka.NET.UI.WinUI;

internal abstract partial class WorkspaceComponent
{
    protected async Task ExportReportAsync(ReportSelection selection, string name, string description, Func<bool> unchanged, CancellationToken ct)
    {
        Validate();
        var path = await Runtime.Files.ChooseOutputPathAsync(name + ".pdf", ".pdf", ct);
        Validate();
        if (string.IsNullOrWhiteSpace(path)) return;
        var confirmed = await Runtime.Interaction.ConfirmAsync($"{name}をPDFに保存",
            $"{description}\n暗号化されないため、保存先と渡す相手を確認してください。\n{path}", ct);
        Validate();
        if (!confirmed) return;
        var request = new ExportReportPdf(selection, path, PersonalDataExportConfirmed: true);
        var result = await Send(selection.Permission, (bus, token) => bus.SendAsync(request, token), ct);
        if (!unchanged() || Dirty) return;
        Status = $"{name}を保存しました（{result.RowCount:N0}件）。";
        await Runtime.Files.OfferOutputActionsAsync(path, ct);

        void Validate()
        {
            EnsureActive(ct);
            if (Dirty || !unchanged()) throw new UseCaseException("REPORT_SOURCE_CHANGED", "出力対象が変わりました。もう一度選んでください。");
        }
    }
}
