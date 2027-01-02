using System.Security.Cryptography;
using Danka.NET.Application.Export;
using Danka.NET.Domain.Tables;
using Zendiator;

namespace Danka.NET.Application.Tables;

public sealed record TableTemplateDetails(Guid Id, long Revision, string NameRaw, string? DescriptionRaw,
    string? BuiltInKey, int SortOrder, TableTemplateDefinition Definition)
{
    public override string ToString() => nameof(TableTemplateDetails);
}

public sealed record GetTableTemplates : IQuery<IReadOnlyList<TableTemplateDetails>>;

public sealed record SaveTableTemplate(Guid OperationId, TableTemplateDetails Template) : ICommand<TableTemplateDetails>
{
    public override string ToString() => nameof(SaveTableTemplate);
}

public sealed record DeleteTableTemplate(Guid OperationId, Guid TemplateId, long ExpectedRevision) : ICommand<Guid>;

public sealed record GetTableRows(TableTemplateDefinition Definition, int TargetYear, Guid[]? ExcludedIds = null) : IQuery<TablePdf>
{
    public override string ToString() => nameof(GetTableRows);
}

public sealed record TableRow(Guid Id, string Name, IReadOnlyList<string> Cells)
{
    public string? Reading { get; init; }
    public override string ToString() => nameof(TableRow);
}

public sealed record TableGroup(string Title, string Subtitle, IReadOnlyList<TableRow> Rows)
{
    public override string ToString() => nameof(TableGroup);
}

public sealed record TablePdf(string Title, TableTemplateDefinition Definition, IReadOnlyList<string> Headers,
    IReadOnlyList<TableGroup> Groups, long ContentSequence = 0) : ReportPdf("table-export", Groups.Sum(g => g.Rows.Count))
{
    public List<string> Warnings { get; } = [];
}

public sealed record PreviewTablePdf(GetTableRows Selection, long? ExpectedContentSequence = null) : IQuery<TablePdfPreview>;

public sealed class TablePdfPreview : IDisposable
{
    private byte[] bytes;
    internal Guid DatasetId { get; }
    internal Guid SessionId { get; }
    internal long ContentSequence { get; }
    public int RowCount { get; }
    public IReadOnlyList<string> Warnings { get; }
    public ReadOnlyMemory<byte> PdfBytes => bytes;

    internal TablePdfPreview(Guid datasetId, Guid sessionId, TablePdf report, byte[] bytes)
    {
        DatasetId = datasetId;
        SessionId = sessionId;
        ContentSequence = report.ContentSequence;
        RowCount = report.RowCount;
        Warnings = report.Warnings;
        this.bytes = bytes;
    }

    public void Dispose() => CryptographicOperations.ZeroMemory(Interlocked.Exchange(ref bytes, []));
}

public sealed record ExportTablePdf(TablePdfPreview Preview, string Destination, bool PersonalDataExportConfirmed = false)
    : ICommand<ReportPdfResult>
{
    public override string ToString() => nameof(ExportTablePdf);
}

public sealed record VerifyTablePreview(TablePdfPreview Preview) : IQuery<bool>;
