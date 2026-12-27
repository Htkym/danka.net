using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Burial;

public sealed partial class BurialService
{
    private readonly WorkspaceExecutor executor;
    public BurialService(IWorkspaceTransactionFactory transactions, AuthenticationSession session, TimeProvider? clock = null) =>
        executor = new(transactions, session, clock ?? TimeProvider.System);

    public ValueTask<IReadOnlyList<BurialSiteDetails>> SitesAsync(CancellationToken cancellationToken = default) =>
        executor.ReadAsync(Permission.Read, (transaction, token) => transaction.Burials.SitesAsync(token), cancellationToken);

    public ValueTask<IReadOnlyList<LocationDetails>> LocationsAsync(Guid siteId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync<IReadOnlyList<LocationDetails>>(Permission.Read, async (transaction, token) =>
            (await transaction.Burials.LocationsAsync(siteId, token).ConfigureAwait(false)).Select(row => new LocationDetails(row.Id, row.Revision, row.BurialSiteId, row.ParentId, row.Kind, row.NameRaw, row.CodeRaw, row.SortOrder)).ToArray(), cancellationToken);

    public ValueTask<BurialCatalog> CatalogAsync(Guid? siteId = null, string? search = null, bool deleted = false, CancellationToken cancellationToken = default)
    {
        InputValidation.Text(search, "検索語", 1024);
        var key = Danka.NET.Domain.Text.SearchText.Normalize(search);
        return executor.ReadAsync(deleted ? Permission.DeleteOrRestore : Permission.Read, async (transaction, token) =>
            (await transaction.Burials.CatalogAsync(siteId, key, deleted, token).ConfigureAwait(false)) with
            {
                ContentChangeSequence = transaction.ContentChangeSequence
            }, cancellationToken);
    }

    public ValueTask<IReadOnlyList<BurialSpaceListRow>> ListAsync(Guid? siteId = null, Guid? locationId = null, string? search = null, bool deleted = false, Guid? householdId = null, int? take = null, CancellationToken cancellationToken = default)
    {
        InputValidation.Text(search, "検索語", 1024);
        if (take is < 1 or > 100) throw new UseCaseException("VALIDATION_FAILED", "一覧の表示範囲を確認してください。");
        var key = Danka.NET.Domain.Text.SearchText.Normalize(search);
        return executor.ReadAsync(deleted ? Permission.DeleteOrRestore : Permission.Read, (transaction, token) =>
            transaction.Burials.ListBurialSpaceAsync(siteId, locationId, key, deleted, householdId, take, token), cancellationToken);
    }

    public ValueTask<BurialSpaceDetails?> GetAsync(Guid id, CancellationToken cancellationToken = default, bool deleted = false) =>
        executor.ReadAsync<BurialSpaceDetails?>(deleted ? Permission.DeleteOrRestore : Permission.Read, async (transaction, token) =>
        {
            var row = await transaction.Burials.FindSpaceAsync(id, token).ConfigureAwait(false);
            return row is null || row.IsDeleted != deleted ? null : (await DetailsAsync(transaction.Burials, [row], token).ConfigureAwait(false))[0];
        }, cancellationToken);

    public ValueTask<IReadOnlyList<BurialSpaceDetails>> SearchAsync(Guid? siteId = null, Guid? locationId = null, string? search = null,
        bool deleted = false, int skip = 0, int take = 100, CancellationToken cancellationToken = default, Guid? householdId = null)
    {
        InputValidation.Text(search, "検索語", 1024);
        if (skip < 0 || take is < 1 or > 100 || householdId == Guid.Empty) throw Invalid();
        var key = Danka.NET.Domain.Text.SearchText.Normalize(search);
        return executor.ReadAsync<IReadOnlyList<BurialSpaceDetails>>(deleted ? Permission.DeleteOrRestore : Permission.Read, async (transaction, token) =>
        {
            var rows = await transaction.Burials.SpacesAsync(siteId, locationId, key, deleted, skip, take, token, householdId).ConfigureAwait(false);
            return await DetailsAsync(transaction.Burials, rows, token).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static async ValueTask<BurialSpaceDetails[]> DetailsAsync(IBurialRepository repository, IReadOnlyList<BurialSpace> rows, CancellationToken token)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(row => row.Id).ToArray();
        var rights = (await repository.RightsAsync(ids, token).ConfigureAwait(false)).ToLookup(r => r.BurialSpaceId);
        var interments = (await repository.IntermentsAsync(ids, token).ConfigureAwait(false)).ToLookup(r => r.BurialSpaceId);
        return rows.Select(row => new BurialSpaceDetails(row.Id, row.Revision, ToInput(row), row.CheckedByUserId, row.CheckedAtUtc, row.IsDeleted,
            rights[row.Id].Select(right => new BurialRightDetails(right.Id, right.Revision, ToInput(right),
                right.EntryKind, right.Status, right.CorrectsRecordId, right.CorrectionReason, right.PredecessorId, right.EndedOn)).ToArray(),
            interments[row.Id].Select(record => new IntermentDetails(record.Id, record.Revision, ToInput(record),
                record.EntryKind, record.Status, record.CorrectsRecordId, record.CorrectionReason, record.PredecessorId, record.EndedOn, record.IntermentKind)).ToArray())).ToArray();
    }

    private static BurialSpaceInput ToInput(BurialSpace row) => new(row.BurialSiteId, row.NumberingScopeNodeId, row.CodeRaw, row.Kind, row.UsageStatus, row.CheckStatus, row.CheckReasonRaw, row.RestrictionStatus, row.RestrictionNoteRaw, row.NoteRaw);
    private static BurialRightInput ToInput(BurialRight row) => new(row.BurialSpaceId, row.HouseholdId, row.HolderPersonId, row.ContactPersonId, row.ContactNoteRaw, row.KnownSince);
    private static IntermentInput ToInput(IntermentRecord row) => new(row.DeceasedRecordId, row.BurialSpaceId, row.IntermentDate, row.NoteRaw);
    private static UseCaseException Invalid() => new("REFERENCE_INVALID", "関連先・識別子・状態の組合せを確認してください。");
    private static UseCaseException Conflict() => LedgerValidation.Conflict();
    private static void CheckRevision(Guid id, long expected, Entity? row)
    {
        if (id == Guid.Empty || expected < 0) throw Invalid();
        if (expected == 0 ? row is not null : row is null || row.Revision != expected) throw Conflict();
    }
}
