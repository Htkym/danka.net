using System.Globalization;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Danka.NET.Application.Common;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Common;
using Danka.NET.Domain.Memorial;

namespace Danka.NET.Application.Export;

public sealed class MemorialCsvService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, IOutputFileStore output, TimeProvider? timeProvider = null)
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly IReadOnlyList<string?> Header =
    [
        "TargetYear", "RuleSetId", "RuleVersion", "InputContentSequence", "DeceasedRecordId", "SecularName", "DharmaName",
        "RelatedHouseholdIds", "RelatedHouseholdLabels", "MemorialLabel", "DeathYear", "YearOffset", "TheoreticalDate", "DateResolution", "ReviewReasons", "ResultKind"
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
            MemorialCandidateBatch batch;
            IReadOnlyList<MemorialInput> inputs;
            await using (var read = await transactions.BeginAsync(token).ConfigureAwait(false))
            {
                var actor = await read.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
                session.Commit(lease, Permission.ExportMemorialCsv, actor, static () => true);
                if (read.ContentChangeSequence != request.ExpectedContentSequence) throw Changed();
                var rule = await read.Memorials.FindAsync(request.RuleSetId, token).ConfigureAwait(false)
                    ?? throw new UseCaseException("RULE_NOT_FOUND", "指定した年忌規則が見つかりません。");
                var items = await read.Memorials.ItemsAsync(rule.Id, token).ConfigureAwait(false);
                inputs = await read.Memorials.ReadInputsAsync(token).ConfigureAwait(false);
                try { batch = MemorialCalculator.Calculate(request.TargetYear, MemorialService.ToSnapshot(rule, items), inputs, read.ContentChangeSequence, clock.GetUtcNow()); }
                catch (DomainValidationException) { throw new UseCaseException("MEMORIAL_CALCULATION_INVALID", "年忌候補を計算できません。規則と過去帳を確認してください。"); }
            }

            var rows = BuildRows(batch, inputs);
            stream = new MemoryStream();
            SafeCsvWriter.Write(stream, rows, token);
            var csv = stream.ToArray();
            bytes = csv;
            await using var file = await output.StageAsync(request.Destination, csv, token).ConfigureAwait(false);
            await using var final = await transactions.BeginAsync(token).ConfigureAwait(false);
            if (final.ContentChangeSequence != batch.InputContentSequence) throw Changed();
            var currentRule = await final.Memorials.FindAsync(request.RuleSetId, token).ConfigureAwait(false);
            if (currentRule is not { Status: RuleSetStatus.Confirmed } || currentRule.Version != batch.RuleVersion) throw Changed();
            var latestActor = await final.ReadUserAccessAsync(lease.User.UserId, token).ConfigureAwait(false);
            return session.Commit(lease, Permission.ExportMemorialCsv, latestActor, () =>
            {
                token.ThrowIfCancellationRequested();
                file.Complete();
                return new MemorialCsvExportResult(batch.Candidates.Count, batch.UnresolvedRecords.Count, batch.InputContentSequence, csv.LongLength);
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

    private static IReadOnlyList<IReadOnlyList<string?>> BuildRows(MemorialCandidateBatch batch, IReadOnlyList<MemorialInput> inputs)
    {
        var inputByRecord = inputs.ToDictionary(value => value.DeceasedRecordId);
        var rows = new List<IReadOnlyList<string?>>(1 + batch.Candidates.Count + batch.UnresolvedRecords.Count) { Header };
        foreach (var candidate in batch.Candidates)
        {
            var households = Order(candidate.Households);
            rows.Add(
            [
                batch.TargetYear.ToString(CultureInfo.InvariantCulture), batch.RuleSetId.ToString("D"), batch.RuleVersion.ToString(CultureInfo.InvariantCulture), batch.InputContentSequence.ToString(CultureInfo.InvariantCulture),
                candidate.DeceasedRecordId.ToString("D"), candidate.SecularName, candidate.DharmaName, HouseholdIds(households), HouseholdLabels(households), candidate.MemorialLabel,
                candidate.DeathYear.ToString(CultureInfo.InvariantCulture), candidate.YearOffset.ToString(CultureInfo.InvariantCulture), candidate.TheoreticalDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                candidate.DateResolution.ToString(), Values(candidate.ReviewReasons), "Candidate"
            ]);
        }
        foreach (var unresolved in batch.UnresolvedRecords)
        {
            var input = inputByRecord[unresolved.DeceasedRecordId];
            var households = Order(input.Households ?? []);
            rows.Add(
            [
                batch.TargetYear.ToString(CultureInfo.InvariantCulture), batch.RuleSetId.ToString("D"), batch.RuleVersion.ToString(CultureInfo.InvariantCulture), batch.InputContentSequence.ToString(CultureInfo.InvariantCulture),
                unresolved.DeceasedRecordId.ToString("D"), input.SecularName, input.DharmaName, HouseholdIds(households), HouseholdLabels(households), null,
                null, null, null, null, Values(unresolved.Reasons), "Unresolved"
            ]);
        }
        return rows;
    }

    private static IReadOnlyList<RelatedHousehold> Order(IEnumerable<RelatedHousehold> households) =>
        households.Where(value => value is not null).GroupBy(value => value.Id).OrderBy(value => value.Key).Select(value => value.First()).ToArray();

    private static string HouseholdIds(IReadOnlyList<RelatedHousehold> households) => Values(households.Select(value => value.Id.ToString("D")));
    private static string HouseholdLabels(IReadOnlyList<RelatedHousehold> households) => Values(households.Select(value => value.DisplayName));
    private static string Values(IEnumerable<string> values) => JsonSerializer.Serialize(values, Json);

    private static void Validate(ExportMemorialCsv request)
    {
        if (!request.PersonalDataExportConfirmed) throw new UseCaseException("PERSONAL_DATA_EXPORT_NOT_CONFIRMED", "個人情報を含むCSVの持ち出しを確認してください。");
        if (request.RuleSetId == Guid.Empty || request.TargetYear is < 1 or > 9999 || request.ExpectedContentSequence < 0 ||
            !string.Equals(Path.GetExtension(request.Destination), ".csv", StringComparison.OrdinalIgnoreCase))
            throw new UseCaseException("MEMORIAL_EXPORT_INVALID", "年忌規則、対象年、表示中の内容、CSVの保存先を確認してください。");
    }

    private static UseCaseException Changed() => new("MEMORIAL_SOURCE_CHANGED", "年忌の入力または規則が変更されています。再計算して確認してください。");
}
