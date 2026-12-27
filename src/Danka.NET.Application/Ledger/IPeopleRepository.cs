using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Ledger;

public sealed record DeceasedPersonInfo(Guid PersonId, Domain.Dates.HistoricalDate? BirthDate, string? DharmaName, string? Reading);

public interface IPeopleRepository
{
    ValueTask<IReadOnlyList<DeceasedListRow>> ListDeceasedAsync(string key, Guid? householdId, bool deleted, int? take, CancellationToken token);
    ValueTask<IReadOnlyList<PersonListRow>> ListPersonAsync(string key, Guid? householdId, bool deleted, int? take, CancellationToken token);
    ValueTask<IReadOnlyList<DeathMembership>> DeathMembershipsAsync(Guid personId, CancellationToken token);
    ValueTask<Person?> FindPersonAsync(Guid id, CancellationToken token);
    ValueTask<DeceasedRecord?> FindDeceasedAsync(Guid id, CancellationToken token);
    ValueTask<IReadOnlyList<DeceasedPersonInfo>> DeceasedPeopleInfoAsync(IReadOnlyCollection<Guid> people, CancellationToken token);
    ValueTask<LinkedDeath?> DeathForPersonAsync(Guid personId, CancellationToken token);
    ValueTask<bool> HasDeceasedAsync(Guid personId, Guid exceptId, CancellationToken token);
    ValueTask<IReadOnlyList<Person>> SearchPeopleAsync(string key, Guid? householdId, bool deleted, int skip, int take, CancellationToken token);
    ValueTask<IReadOnlyList<DeceasedRecord>> SearchDeceasedAsync(string key, Guid? householdId, bool deleted, int skip, int take, CancellationToken token);
    ValueTask<IReadOnlyList<PersonSearchAlias>> AliasesAsync(IReadOnlyCollection<Guid> ids, CancellationToken token);
    ValueTask<IReadOnlyList<PersonHouseholdLink>> PersonHouseholdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token);
    ValueTask<IReadOnlyList<DeceasedHouseholdLink>> DeceasedHouseholdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken token);
    ValueTask<IReadOnlyList<DeceasedPersonLink>> DeceasedPeopleAsync(IReadOnlyCollection<Guid> ids, CancellationToken token);
    ValueTask<DharmaNameRecord?> CurrentDharmaNameAsync(Guid personId, CancellationToken token);
    ValueTask<IReadOnlyList<DharmaNameRecord>> DharmaNamesAsync(Guid personId, CancellationToken token);
    ValueTask SupersedeDharmaNameAsync(DharmaNameRecord current, CancellationToken token);
    ValueTask<bool> IsRepresentativeAsync(Guid personId, Guid householdId, CancellationToken token);
    ValueTask<bool> HasPersonDependenciesAsync(Guid personId, CancellationToken token);
    ValueTask<bool> HasDeceasedDependenciesAsync(Guid deceasedId, CancellationToken token);
    void Add(Person person);
    void Add(PersonSearchAlias alias);
    void Add(PersonHouseholdLink link);
    void Add(DeceasedRecord deceased);
    void Add(DeceasedHouseholdLink link);
    void Add(DeceasedPersonLink link);
    void Add(DharmaNameRecord name);
    void Update(Person person);
    void Update(DeceasedRecord deceased);
}
