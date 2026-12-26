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
        executor.ReadAsync<IReadOnlyList<BurialSiteDetails>>(Permission.Read, async (transaction, token) =>
        {
            var results = new List<BurialSiteDetails>();
            foreach (var row in await transaction.Burials.SitesAsync(token).ConfigureAwait(false))
            {
                var locations = await transaction.Burials.LocationsAsync(row.Id, token).ConfigureAwait(false);
                results.Add(new(row.Id, row.Revision, new(row.NameRaw, row.Kind, row.NoteRaw), locations.Single(value => value.Kind == LocationKind.Root).Id));
            }
            return results;
        }, cancellationToken);

    public ValueTask<IReadOnlyList<LocationDetails>> LocationsAsync(Guid siteId, CancellationToken cancellationToken = default) =>
        executor.ReadAsync<IReadOnlyList<LocationDetails>>(Permission.Read, async (transaction, token) =>
            (await transaction.Burials.LocationsAsync(siteId, token).ConfigureAwait(false)).Select(row => new LocationDetails(row.Id, row.Revision, row.BurialSiteId, row.ParentId, row.Kind, row.NameRaw, row.CodeRaw, row.SortOrder)).ToArray(), cancellationToken);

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
            return row is null || row.IsDeleted != deleted ? null : await DetailsAsync(transaction.Burials, row, token).ConfigureAwait(false);
        }, cancellationToken);

    public ValueTask<IReadOnlyList<BurialSpaceDetails>> SearchAsync(Guid? siteId = null, Guid? locationId = null, string? search = null,
        bool deleted = false, int skip = 0, int take = 100, CancellationToken cancellationToken = default, Guid? householdId = null)
    {
        InputValidation.Text(search, "検索語", 1024);
        if (skip < 0 || take is < 1 or > 100 || householdId == Guid.Empty) throw Invalid();
        var key = Danka.NET.Domain.Text.SearchText.Normalize(search);
        return executor.ReadAsync<IReadOnlyList<BurialSpaceDetails>>(deleted ? Permission.DeleteOrRestore : Permission.Read, async (transaction, token) =>
        {
            var results = new List<BurialSpaceDetails>();
            // ponytail: load relations for at most100 displayed rows; batch if measured list latency requires it.
            foreach (var row in await transaction.Burials.SpacesAsync(siteId, locationId, key, deleted, skip, take, token, householdId).ConfigureAwait(false))
                results.Add(await DetailsAsync(transaction.Burials, row, token).ConfigureAwait(false));
            return results;
        }, cancellationToken);
    }

    private static async ValueTask<BurialSpaceDetails> DetailsAsync(IBurialRepository repository, BurialSpace row, CancellationToken token) =>
        new(row.Id, row.Revision, ToInput(row), row.CheckedByUserId, row.CheckedAtUtc, row.IsDeleted,
            (await repository.RightsAsync(row.Id, token).ConfigureAwait(false)).Select(right => new BurialRightDetails(right.Id, right.Revision, ToInput(right), right.EntryKind, right.Status, right.CorrectsRecordId, right.CorrectionReason, right.PredecessorId, right.EndedOn)).ToArray(),
            (await repository.IntermentsAsync(row.Id, token).ConfigureAwait(false)).Select(record => new IntermentDetails(record.Id, record.Revision, ToInput(record), record.EntryKind, record.Status, record.CorrectsRecordId, record.CorrectionReason, record.PredecessorId, record.EndedOn, record.IntermentKind)).ToArray());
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
