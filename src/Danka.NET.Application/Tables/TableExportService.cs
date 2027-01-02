using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using ZenMapper;

namespace Danka.NET.Application.Tables;

internal sealed class TableMappingProfile : Profile
{
    public TableMappingProfile() =>
        CreateMap<TableExportTemplate, TableTemplateDetails>()
            .ForMember(d => d.Definition, o => o.MapFrom(s => TableTemplates.Parse(s.DefinitionJson)));
}

public sealed class TableExportService(IWorkspaceTransactionFactory transactions, AuthenticationSession session,
    IReportPdfRenderer renderer, IOutputFileStore output, TimeProvider? timeProvider = null)
{
    private const Permission Export = Permission.ExportLedgerPdf;
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly WorkspaceExecutor executor = new(transactions, session, timeProvider ?? TimeProvider.System);

    public ValueTask<IReadOnlyList<TableTemplateDetails>> ListAsync(CancellationToken cancellationToken = default) =>
        executor.ReadAsync<IReadOnlyList<TableTemplateDetails>>(Permission.EditLedger, async (read, token) =>
            (await read.Tables.ListAsync(token).ConfigureAwait(false))
                .Select(TableMappingProfileMaps.MapToTableTemplateDetails).ToArray(), cancellationToken);

    public ValueTask<TableTemplateDetails> SaveAsync(SaveTableTemplate request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        TableTemplates.Validate(request.Template);
        return executor.ExecuteAsync(request.OperationId, "TableTemplate.Save.v1", Permission.EditLedger, request,
            async (op, frozen, token) =>
            {
                var repository = op.Transaction.Tables;
                var input = frozen.Template;
                var current = await repository.FindAsync(input.Id, token).ConfigureAwait(false);
                if (current is null ? input.Revision != 0 : current.IsDeleted || input.Revision != current.Revision)
                    throw Conflict();
                if (input.BuiltInKey != current?.BuiltInKey) throw TableTemplates.Invalid();
                var before = current is null ? null : TableMappingProfileMaps.MapToTableTemplateDetails(current);
                var template = current ?? new TableExportTemplate { Id = input.Id };
                template.NameRaw = input.NameRaw;
                template.DescriptionRaw = input.DescriptionRaw;
                template.SortOrder = input.SortOrder;
                template.DefinitionJson = TableTemplates.Serialize(input.Definition);
                if (current is null) repository.Add(template); else repository.Update(template);
                var after = input with { Revision = checked(input.Revision + 1) };
                op.Audit(nameof(TableExportTemplate), input.Id, current is null ? "Create" : "Update", new { before, after });
                return after;
            }, cancellationToken);
    }

    public ValueTask<Guid> DeleteAsync(DeleteTableTemplate request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return executor.ExecuteAsync(request.OperationId, "TableTemplate.Delete.v1", Permission.EditLedger, request,
            async (op, frozen, token) =>
            {
                var repository = op.Transaction.Tables;
                var template = await repository.FindAsync(frozen.TemplateId, token).ConfigureAwait(false);
                if (template is null || template.IsDeleted || template.Revision != frozen.ExpectedRevision) throw Conflict();
                if (template.BuiltInKey is not null)
                    throw new UseCaseException("TABLE_BUILTIN", "組み込みの表は削除できません。標準設定に戻すことができます。");
                template.IsDeleted = true;
                template.DeletedAtUtc = op.Time;
                template.DeletedByUserId = op.ActorId;
                repository.Update(template);
                op.Audit(nameof(TableExportTemplate), template.Id, "Delete", new { template.NameRaw });
                return template.Id;
            }, cancellationToken);
    }

    public ValueTask<TablePdf> RowsAsync(GetTableRows request, CancellationToken cancellationToken = default)
    {
        var frozen = Freeze(request);
        return executor.ReadAsync(Export, (read, token) => TableSelection.ReadAsync(read, frozen, clock, token), cancellationToken);
    }

    public async ValueTask<TablePdfPreview> PreviewAsync(PreviewTablePdf request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = session.Capture(Export);
        var frozen = Freeze(request.Selection);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        var (datasetId, report) = await executor.ReadAsync(Export, async (read, ct) =>
        {
            if (request.ExpectedContentSequence is { } expected && read.ContentChangeSequence != expected) throw Changed();
            return (read.DatasetId, await TableSelection.ReadAsync(read, frozen, clock, ct).ConfigureAwait(false));
        }, token).ConfigureAwait(false);
        if (report.RowCount == 0 && !(report.Definition.Layout is { SkipEmptyGroups: false, ShowGroupHeader: true } &&
            report.Groups.Any(g => g.Title.Length != 0)))
            throw new UseCaseException("REPORT_EMPTY", "表に載せる人や世帯を選んでください。");
        var bytes = await Task.Run(() => renderer.Render(report, token), token).ConfigureAwait(false);
        try
        {
            var preview = new TablePdfPreview(datasetId, lease.SessionId, report, bytes);
            await VerifyAsync(new(preview), token).ConfigureAwait(false);
            return preview;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw;
        }
    }

    public ValueTask<bool> VerifyAsync(VerifyTablePreview request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = session.Capture(Export);
        return executor.ReadAsync(Export, (read, _) =>
        {
            Verify(request.Preview, read, lease);
            return ValueTask.FromResult(true);
        }, cancellationToken);
    }

    public async ValueTask<ReportPdfResult> ExportAsync(ExportTablePdf request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = session.Capture(Export);
        if (!request.PersonalDataExportConfirmed)
            throw new UseCaseException("PERSONAL_DATA_EXPORT_NOT_CONFIRMED", "表の内容と保存先を確認してください。");
        if (!string.Equals(Path.GetExtension(request.Destination), ".pdf", StringComparison.OrdinalIgnoreCase))
            throw new UseCaseException("REPORT_PATH_INVALID", "PDFの保存先を確認してください。");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        var preview = request.Preview;
        await VerifyAsync(new(preview), token).ConfigureAwait(false);
        var bytes = preview.PdfBytes.ToArray();
        try
        {
            await using var file = await output.StageAsync(request.Destination, bytes, token).ConfigureAwait(false);
            await using var final = await transactions.BeginAsync(token).ConfigureAwait(false);
            Verify(preview, final, lease);
            var actor = await final.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
            return session.Commit(lease, Export, actor, () =>
            {
                token.ThrowIfCancellationRequested();
                var result = new ReportPdfResult("table-export", preview.RowCount, bytes.LongLength);
                var op = new WorkspaceOperation(final, lease.User.UserId, Guid.NewGuid(), clock.GetUtcNow());
                op.Audit(nameof(DatasetMetadata), final.DatasetId, "ExportPdf", new { sequence = preview.ContentSequence, result });
                file.Complete(() => final.CommitMaintenance(op.Audits, CancellationToken.None));
                return result;
            });
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static GetTableRows Freeze(GetTableRows request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TargetYear is < 1 or > 9999 || !TableDefinitionValidator.ValidIds(request.ExcludedIds))
            throw TableTemplates.Invalid();
        return request with { Definition = TableTemplates.Parse(TableTemplates.Serialize(request.Definition)),
            ExcludedIds = request.ExcludedIds?.ToArray() };
    }

    private static void Verify(TablePdfPreview preview, IReadOnlyWorkspaceTransaction read, SessionLease lease)
    {
        if (preview is null || preview.PdfBytes.IsEmpty || preview.SessionId != lease.SessionId ||
            preview.DatasetId != read.DatasetId || preview.ContentSequence != read.ContentChangeSequence) throw Changed();
    }

    private static UseCaseException Changed() => new("REPORT_SOURCE_CHANGED", "台帳が変更されています。もう一度表を確認してください。");
    private static UseCaseException Conflict() => new("CONFLICT", "表の設定が変更されています。最新の内容を確認してください。");
}
