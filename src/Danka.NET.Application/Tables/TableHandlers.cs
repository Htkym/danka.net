using Danka.NET.Application.Export;
using Zendiator;

namespace Danka.NET.Application.Tables;

[Handler]
public sealed class GetTableTemplatesHandler(TableExportService service)
    : IQueryHandler<GetTableTemplates, IReadOnlyList<TableTemplateDetails>>
{
    public ValueTask<IReadOnlyList<TableTemplateDetails>> HandleAsync(GetTableTemplates request, CancellationToken token) =>
        service.ListAsync(token);
}

[Handler]
public sealed class SaveTableTemplateHandler(TableExportService service) : ICommandHandler<SaveTableTemplate, TableTemplateDetails>
{
    public ValueTask<TableTemplateDetails> HandleAsync(SaveTableTemplate request, CancellationToken token) =>
        service.SaveAsync(request, token);
}

[Handler]
public sealed class DeleteTableTemplateHandler(TableExportService service) : ICommandHandler<DeleteTableTemplate, Guid>
{
    public ValueTask<Guid> HandleAsync(DeleteTableTemplate request, CancellationToken token) => service.DeleteAsync(request, token);
}

[Handler]
public sealed class GetTableRowsHandler(TableExportService service) : IQueryHandler<GetTableRows, TablePdf>
{
    public ValueTask<TablePdf> HandleAsync(GetTableRows request, CancellationToken token) => service.RowsAsync(request, token);
}

[Handler]
public sealed class PreviewTablePdfHandler(TableExportService service) : IQueryHandler<PreviewTablePdf, TablePdfPreview>
{
    public ValueTask<TablePdfPreview> HandleAsync(PreviewTablePdf request, CancellationToken token) => service.PreviewAsync(request, token);
}

[Handler]
public sealed class VerifyTablePreviewHandler(TableExportService service) : IQueryHandler<VerifyTablePreview, bool>
{
    public ValueTask<bool> HandleAsync(VerifyTablePreview request, CancellationToken token) => service.VerifyAsync(request, token);
}

[Handler]
public sealed class ExportTablePdfHandler(TableExportService service) : ICommandHandler<ExportTablePdf, ReportPdfResult>
{
    public ValueTask<ReportPdfResult> HandleAsync(ExportTablePdf request, CancellationToken token) => service.ExportAsync(request, token);
}
