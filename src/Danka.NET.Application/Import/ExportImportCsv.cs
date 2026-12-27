using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Zendiator;

namespace Danka.NET.Application.Import;

public sealed record ExportImportCsv(string Destination, CsvImportKind Kind, CsvPreview? Errors = null) : ICommand<int>
{
    public override string ToString() => nameof(ExportImportCsv);
}

[Handler]
public sealed class ExportImportCsvHandler(IWorkspaceTransactionFactory transactions, AuthenticationSession session,
    IOutputFileStore output) : ICommandHandler<ExportImportCsv, int>
{
    public async ValueTask<int> HandleAsync(ExportImportCsv request, CancellationToken cancellationToken)
    {
        const Permission permission = Permission.PortableExportOrImport;
        var lease = session.Capture(permission);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lease.CancellationToken, cancellationToken);
        var token = linked.Token;
        if (!string.Equals(Path.GetExtension(request.Destination), ".csv", StringComparison.OrdinalIgnoreCase))
            throw new UseCaseException("OUTPUT_PATH_INVALID", "拡張子が.csvのファイル名を指定してください。");
        using var stream = new MemoryStream();
        try
        {
            if (request.Errors is { } preview)
            {
                if (preview.SessionId != lease.SessionId || preview.Kind != request.Kind || preview.InvalidCount == 0)
                    throw new UseCaseException("CSV_RECHECK", "検査結果を確認してください。");
                preview.WriteErrors(stream, token);
            }
            else CsvLayout.For(request.Kind).WriteTemplate(stream);
            var length = checked((int)stream.Length);
            await using var file = await output.StageAsync(request.Destination, stream.GetBuffer().AsMemory(0, length), token).ConfigureAwait(false);
            await using var read = await transactions.BeginReadAsync(lease.User.UserId, token).ConfigureAwait(false);
            var actor = await read.FinishAsync(token).ConfigureAwait(false);
            return session.Commit(lease, permission, actor, () =>
            {
                token.ThrowIfCancellationRequested();
                file.Complete();
                return length;
            });
        }
        finally { CryptographicOperations.ZeroMemory(stream.GetBuffer()); }
    }
}
