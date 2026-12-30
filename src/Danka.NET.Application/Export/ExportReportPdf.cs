using Danka.NET.Application.Genealogy;
using Danka.NET.Application.Security;
using Zendiator;

namespace Danka.NET.Application.Export;

public abstract record ReportSelection
{
    public sealed record FamilyTree(GetFamilyTree Query, long ContentSequence, bool Office) : ReportSelection;
    public sealed record DaySchedule(Guid DeceasedId, long Revision, Guid RuleId) : ReportSelection;
    public sealed record Register(bool Vertical, IReadOnlyList<(Guid Id, long Revision)> Rows) : ReportSelection;
    public sealed record Memorial(Guid RuleId, int TargetYear, long ContentSequence, IReadOnlyList<(Guid Id, Guid? Item)> Rows,
        bool AddressLabels) : ReportSelection;
    public sealed record InternalMap(Guid RevisionId, long Revision, Guid? FocusShapeId = null, bool IncludeInternalBackground = false) : ReportSelection;
    public Permission Permission => this is InternalMap ? Permission.ExportInternalMap : Permission.ExportLedgerPdf;
}

public sealed record ExportReportPdf(ReportSelection Selection, string Destination, bool PersonalDataExportConfirmed = false)
    : ICommand<ReportPdfResult>
{
    public override string ToString() => nameof(ExportReportPdf);
}

public sealed record ReportPdfResult(string TemplateId, int RowCount, long BytesWritten);

[Handler]
public sealed class ExportReportPdfHandler(ReportPdfService service) : ICommandHandler<ExportReportPdf, ReportPdfResult>
{
    public ValueTask<ReportPdfResult> HandleAsync(ExportReportPdf request, CancellationToken cancellationToken) =>
        service.ExportAsync(request, cancellationToken);
}
