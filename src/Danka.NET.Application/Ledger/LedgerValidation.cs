using Danka.NET.Application.Common;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;

namespace Danka.NET.Application.Ledger;

internal static class LedgerValidation
{
    internal static void DateText(HistoricalDate? value)
    {
        InputValidation.Text(value?.RawText, "日付の原記載", 2048);
        InputValidation.Text(value?.BasisNoteRaw, "日付の換算根拠", 4096);
    }

    internal static HistoricalDate? Date(HistoricalDate? value, HistoricalDate? before, WorkspaceOperation operation)
    {
        if (value is null) return null;
        // Confirmation identities and timestamps are application-owned, never accepted from the request.
        var normalized = value == before ? before! with { } : value with
        {
            VerifiedByUserId = value.VerificationStatus == VerificationStatus.Confirmed ? operation.ActorId : null,
            VerifiedAtUtc = value.VerificationStatus == VerificationStatus.Confirmed ? operation.Time : null
        };
        if (normalized.Validate().Count != 0) throw new UseCaseException("DATE_INVALID", "日付の精度・暦・年月日と、確認状態・換算根拠を確認してください。");
        return normalized;
    }

    internal static void Relations<T>(IReadOnlyList<T>? values, Func<T, Guid> getTarget)
    {
        if (values is null || values.Count > 200 || values.Any(value => value is null) || values.Select(getTarget).Distinct().Count() != values.Count)
            throw LedgerRelations.Invalid();
    }

    internal static UseCaseException Conflict() => new("CONFLICT", "保存先の内容が変更されています。入力を保持したまま最新の内容を確認してください。");
}
