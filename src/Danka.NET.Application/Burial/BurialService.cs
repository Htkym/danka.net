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
            (await transaction.Burials.LocationsAsync(siteId, token).ConfigureAwait(false)).Select(BurialMappingProfileMaps.MapToLocationDetails).ToArray(), cancellationToken);

    public ValueTask<BurialCatalog> CatalogAsync(Guid? siteId = null, string? search = null, bool deleted = false, CancellationToken cancellationToken = default)
    {
        var key = InputValidation.Search(search);
        return executor.ReadAsync(deleted ? Permission.DeleteOrRestore : Permission.Read, async (transaction, token) =>
            (await transaction.Burials.CatalogAsync(siteId, key, deleted, token).ConfigureAwait(false)) with
            {
                ContentChangeSequence = transaction.ContentChangeSequence
            }, cancellationToken);
    }

    public ValueTask<IReadOnlyList<BurialSpaceListRow>> ListAsync(Guid? siteId = null, Guid? locationId = null, string? search = null, bool deleted = false, Guid? householdId = null, int? take = null, bool intermentOnly = false, CancellationToken cancellationToken = default)
    {
        var key = InputValidation.Search(search, take);
        return executor.ReadAsync(deleted ? Permission.DeleteOrRestore : Permission.Read, (transaction, token) =>
            transaction.Burials.ListBurialSpaceAsync(siteId, locationId, key, deleted, householdId, take, intermentOnly, token), cancellationToken);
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
        var key = InputValidation.Search(search, take, skip, Invalid, householdId);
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
        var tablets = rows.Any(row => row.Kind == BurialSpaceKind.MemorialTabletSlot)
            ? (await repository.TabletsAsync(ids, token).ConfigureAwait(false)).ToDictionary(row => row.BurialSpaceId)
            : null;
        return rows.Select(row => new BurialSpaceDetails(row.Id, row.Revision, BurialMappingProfileMaps.MapToBurialSpaceInput(row),
            row.CheckedByUserId, row.CheckedAtUtc, row.IsDeleted,
            rights[row.Id].Select(BurialMappingProfileMaps.MapToBurialRightDetails).ToArray(),
            interments[row.Id].Select(BurialMappingProfileMaps.MapToIntermentDetails).ToArray(),
            tablets?.GetValueOrDefault(row.Id) is { } tablet ? BurialMappingProfileMaps.MapToMemorialTabletDetails(tablet) : null)).ToArray();
    }

    internal const string InvalidMessage = "関連先・識別子・状態の組合せを確認してください。";
    private static UseCaseException Invalid() => new("REFERENCE_INVALID", InvalidMessage);
    private static UseCaseException Conflict() => LedgerValidation.Conflict();
    private static void CheckRevision(Guid id, long expected, Entity? row)
    {
        if (id == Guid.Empty || expected < 0) throw Invalid();
        if (expected == 0 ? row is not null : row is null || row.Revision != expected) throw Conflict();
    }
}
