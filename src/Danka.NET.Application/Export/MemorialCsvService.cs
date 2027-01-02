using System.Globalization;
using System.Security.Cryptography;
using Danka.NET.Application.Common;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Memorial;

namespace Danka.NET.Application.Export;

public sealed class MemorialCsvService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, IOutputFileStore output, TimeProvider? timeProvider = null)
{
    private static readonly string[] Header =
    [
        "対象年", "状態", "世帯名", "代表者氏名", "敬称", "郵便番号", "住所", "電話番号", "地区", "区分",
        "回忌名", "命日", "命日原記載", "俗名", "戒名・法名", "年忌予定日", "要確認理由"
    ];

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public async ValueTask<MemorialCsvExportResult> ExportAsync(ExportMemorialCsv request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var lease = session.Capture(Permission.ExportMemorialCsv);
        Validate(request);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.CancellationToken);
        var token = linked.Token;
        byte[]? bytes = null;
        MemoryStream? stream = null;
        try
        {
            MemorialSheet sheet;
            await using (var read = await transactions.BeginReadAsync(lease.User.UserId, token).ConfigureAwait(false))
            {
                var actor = read.Actor;
                session.Commit(lease, Permission.ExportMemorialCsv, actor, static () => true);
                if (read.ContentChangeSequence != request.ExpectedContentSequence) throw Changed();
                sheet = request.Sheet ?? await MemorialSheet.ReadAsync(read, request.TargetYear, request.RuleSetId, clock.GetUtcNow(), token).ConfigureAwait(false);
                if (sheet.DatasetId != read.DatasetId || sheet.Batch.InputContentSequence != request.ExpectedContentSequence ||
                    sheet.Batch.TargetYear != request.TargetYear || sheet.Batch.RuleSetId != request.RuleSetId) throw Changed();
                var latest = await read.FinishAsync(token).ConfigureAwait(false);
                session.Commit(lease, Permission.ExportMemorialCsv, latest, static () => true);
            }

            var batch = sheet.Batch;
            var filter = request.Filter ?? new();
            var matching = sheet.Select(filter, request.Kind == MemorialCsvKind.MailMerge);
            if (matching.Count == 0) throw new UseCaseException("NO_MATCHING_ROWS", "選んだ条件で出力できる年忌の対象者がいません。");
            var unresolved = matching.Count(r => r.Item is null);
            stream = new MemoryStream();
            SafeCsvWriter.Write(stream, matching.Select(row => Cells(row, batch.TargetYear, filter.DistrictId)).Prepend(Header), token);
            var csv = stream.ToArray();
            bytes = csv;
            await using var file = await output.StageAsync(request.Destination, csv, token).ConfigureAwait(false);
            await using var final = await transactions.BeginAsync(token).ConfigureAwait(false);
            if (final.DatasetId != sheet.DatasetId || final.ContentChangeSequence != batch.InputContentSequence) throw Changed();
            var currentRule = await final.Memorials.FindAsync(request.RuleSetId, token).ConfigureAwait(false);
            if (currentRule is not { Status: RuleSetStatus.Confirmed } || currentRule.Version != batch.RuleVersion) throw Changed();
            var latestActor = await final.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
            return session.Commit(lease, Permission.ExportMemorialCsv, latestActor, () =>
            {
                token.ThrowIfCancellationRequested();
                var result = new MemorialCsvExportResult(matching.Count - unresolved, unresolved, batch.InputContentSequence, csv.LongLength);
                var operation = new WorkspaceOperation(final, lease.User.UserId, Guid.NewGuid(), clock.GetUtcNow());
                operation.Audit(nameof(DatasetMetadata), sheet.DatasetId, "ExportMemorialCsv",
                    new { batch.RuleSetId, batch.TargetYear, kind = request.Kind.ToString(), filter.DistrictId,
                        status = filter.Review.ToString(), searched = filter.Search.Length > 0, result });
                file.Complete(() => final.CommitMaintenance(operation.Audits, CancellationToken.None));
                return result;
            });
        }
        finally
        {
            if (bytes is not null) CryptographicOperations.ZeroMemory(bytes);
            if (stream is not null)
            {
                stream.GetBuffer().AsSpan(0, checked((int)stream.Length)).Clear();
                stream.Dispose();
            }
        }
    }

    private static IReadOnlyList<string?> Cells(MemorialRow row, int year, Guid? district)
    {
        var homes = row.Households.Where(h => district is null || h.DistrictId == district).ToArray();
        var home = homes.Length == 1 ? homes[0] : null;
        var reason = row.Households.Count switch
        {
            0 => "関連世帯なし", > 1 => "宛先が複数", _ when home?.CanMail != true => "代表者または住所が未登録", _ => ""
        };
        var death = row.Death;
        var date = death.GetDateOrNull()?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) ??
            (death.GregorianYear is { } y ? death.Month is { } m ? $"{y}年{m}月" : $"{y}年" : "");
        return
        [
            year.ToString(CultureInfo.InvariantCulture), row.State switch
            {
                MemorialReview.Unresolved => MemorialText.Unresolved, MemorialReview.Check => "要確認", _ => "確認済み"
            },
            string.Join("・", homes.Select(h => h.HouseholdName)), home?.RepresentativeName,
            string.IsNullOrWhiteSpace(home?.RepresentativeName) ? "" : "様", home?.PostalCode, home?.Address, home?.Phone,
            home?.District, home?.Category, row.Label, date, death.RawText, row.Name, row.Dharma,
            row.Due == "未定" ? "" : row.Due, string.Join("・", new[] { row.Reasons, reason }.Where(r => r.Length > 0))
        ];
    }

    private static void Validate(ExportMemorialCsv request)
    {
        if (!request.PersonalDataExportConfirmed) throw new UseCaseException("PERSONAL_DATA_EXPORT_NOT_CONFIRMED", "個人情報を含むCSVの持ち出しを確認してください。");
        if (request.Filter is { } filter) InputValidation.Text(filter.Search, "検索語", 1024);
        if (!Enum.IsDefined(request.Kind) || request.Filter is { } conditions && !Enum.IsDefined(conditions.Review) ||
            request.RuleSetId == Guid.Empty || request.TargetYear is < 1 or > 9999 || request.ExpectedContentSequence < 0 ||
            !string.Equals(Path.GetExtension(request.Destination), ".csv", StringComparison.OrdinalIgnoreCase))
            throw new UseCaseException("MEMORIAL_EXPORT_INVALID", "年忌の設定、対象年、表示中の内容、CSVの保存先を確認してください。");
    }

    private static UseCaseException Changed() => new("MEMORIAL_SOURCE_CHANGED", "過去帳か年忌の設定が変わりました。もう一度「対象者を表示」を押して確認してください。");
}
