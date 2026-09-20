using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record GetPeople(string? Search = null, Guid? HouseholdId = null, bool Deleted = false, int Skip = 0, int Take = 100) : IQuery<IReadOnlyList<PersonDetails>>
{
    public override string ToString() => nameof(GetPeople);
}
