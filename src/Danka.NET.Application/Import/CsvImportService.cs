using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Import;

public sealed class CsvImportService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, TimeProvider? clock = null)
{
    public const int MaxFileBytes = 32 * 1024 * 1024;
    private const Permission Access = Permission.PortableExportOrImport;
    private readonly WorkspaceExecutor executor = new(transactions, session, clock ?? TimeProvider.System);

    public async ValueTask<CsvPreview> PreviewAsync(PreviewCsvImport request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = session.Capture(Access);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Source.Length > MaxFileBytes) throw new UseCaseException("CSV_TOO_LARGE", "ファイルを32 MiB以内に分けてください。");
        var mapping = request.ColumnNames is null ? new Dictionary<string, string>() : new(request.ColumnNames, StringComparer.Ordinal);
        var kind = request.Kind;
        var bytes = request.Source.ToArray();
        try
        {
            return await executor.ReadAsync<CsvPreview>(Access, async (transaction, token) =>
            {
                session.EnsureCurrent(lease);
                var document = CsvDocument.Read(kind, bytes, mapping, token);
                var references = await transaction.Imports.ReadAsync(kind, token).ConfigureAwait(false);
                var rows = new CsvInspection(document, references).Check(token);
                return new CsvPreview(document, rows, lease.SessionId, transaction.DatasetId, transaction.ContentChangeSequence);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public ValueTask<CsvImportResult> ApproveAsync(ApproveCsvImport request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = session.Capture(Access);
        var preview = request.Preview;
        if (!request.Approved || preview is not { CanApprove: true })
            throw new UseCaseException("CSV_APPROVAL", "エラーを修正し、取込内容を確認して承認してください。");
        if (preview.SessionId != lease.SessionId) throw Stale();
        var confirmation = new Confirmation(preview.BatchId, preview.Kind, preview.Document.Digest, preview.DatasetId, preview.ContentSequence);
        return executor.ExecuteAsync(confirmation.BatchId, "CsvImport.Approve.v1", Access, confirmation, async (operation, input, token) =>
        {
            session.EnsureCurrent(lease);
            var transaction = operation.Transaction;
            var source = preview.Document;
            if (transaction.DatasetId != input.DatasetId) throw Stale();
            var references = await transaction.Imports.ReadAsync(input.Kind, token).ConfigureAwait(false);
            var inspection = new CsvInspection(source, references);
            var rows = inspection.Check(token);
            if (rows.Any(row => !row.Errors.IsEmpty) || transaction.ContentChangeSequence != input.ContentSequence) throw Stale();
            var batch = new CsvImportBatch
            {
                Id = input.BatchId, Kind = input.Kind, EncodingName = source.EncodingName,
                ApprovedByUserId = operation.ActorId, RowCount = rows.Length
            };
            transaction.Imports.Add(batch);
            inspection.Stage(new CsvWriter(operation, batch), token);
            operation.Audit(nameof(CsvImportBatch), batch.Id, "ApproveCsvImport", null,
                new { batch.Kind, batch.EncodingName, batch.RowCount, batch.RecordCount, input.Digest });
            return new CsvImportResult(batch.Id, rows.Length, false, operation.ResultContentSequence);
        }, cancellationToken);
    }

    public ValueTask<IReadOnlyList<CsvImportHistoryItem>> GetHistoryAsync(CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Access, (transaction, token) => transaction.Imports.HistoryAsync(token), cancellationToken);

    public async ValueTask<CsvImportResult> UndoAsync(UndoCsvImport request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Approved || request.BatchId == Guid.Empty)
            throw new UseCaseException("CSV_APPROVAL", "一括取消の対象を確認してください。");
        InputValidation.Text(request.Reason, "取消理由", 2048, true);
        try
        {
            return await executor.ExecuteAsync(request.OperationId, "CsvImport.Undo.v1", Permission.DeleteOrRestore, request,
                async (operation, input, token) =>
                {
                    var batch = await operation.Transaction.Imports.StageUndoAsync(input.BatchId, token).ConfigureAwait(false);
                    batch.CancelledByUserId = operation.ActorId;
                    batch.CancelledAtUtc = operation.Time;
                    batch.CancelReason = input.Reason;
                    operation.Audit(nameof(CsvImportBatch), batch.Id, "UndoCsvImport", input.Reason,
                        new { batch.Kind, batch.RowCount, batch.RecordCount });
                    return new CsvImportResult(batch.Id, batch.RowCount, true, operation.ResultContentSequence);
                }, cancellationToken).ConfigureAwait(false);
        }
        catch (UseCaseException error) when (error.Code == "CONSTRAINT_FAILED")
        {
            throw new UseCaseException("CSV_BATCH_IN_USE", "取込後に追加された関連があります。記録は取り消されていません。");
        }
    }

    private static UseCaseException Stale() => new("CSV_RECHECK", "台帳または利用者が変わりました。CSVを再検査して確認してください。");
    private sealed record Confirmation(Guid BatchId, CsvImportKind Kind, string Digest, Guid DatasetId, long ContentSequence);
}
