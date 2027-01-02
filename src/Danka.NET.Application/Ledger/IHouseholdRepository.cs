using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Ledger;

public interface IHouseholdRepository
{
    ValueTask<IReadOnlyList<HouseholdListRow>> ListHouseholdAsync(string key, Guid? districtId, Guid? categoryId, bool deleted, int? take, CancellationToken token);
    ValueTask<HouseholdDetails?> GetDetailsAsync(Guid id, bool deleted, CancellationToken cancellationToken);
    ValueTask<Household?> FindAsync(Guid id, CancellationToken cancellationToken);
    ValueTask<IReadOnlyList<HouseholdDetails>> SearchAsync(string searchKey, Guid? districtId, Guid? categoryId, bool deleted, int skip, int take, CancellationToken cancellationToken);
    ValueTask<bool> CodeInUseAsync(string key, Guid except, CancellationToken cancellationToken);
    ValueTask<bool> IsActiveLookupAsync(Guid id, LookupKind kind, CancellationToken cancellationToken);
    ValueTask<bool> IsActivePersonAsync(Guid id, CancellationToken cancellationToken);
    ValueTask<bool> HasPersonLinkAsync(Guid householdId, Guid personId, CancellationToken cancellationToken);
    ValueTask<bool> HasDependenciesAsync(Guid householdId, CancellationToken cancellationToken);
    void Add(Household household);
    void Update(Household household);
    void AddPersonLink(PersonHouseholdLink link);
}
