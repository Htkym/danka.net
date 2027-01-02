using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record PersonListRow(Guid Id, bool IsDeleted, string NameRaw, string? ReadingRaw, string? PhoneRaw, string? AddressRaw, string? BirthDateRaw, string Aliases, string Households, string? RelationshipRaw)
{
    public string? DharmaNameRaw { get; init; }
    public string? DharmaReadingRaw { get; init; }
    public string? AliasReadings { get; init; }
    public bool IsDeceased { get; init; }
    public override string ToString() => nameof(PersonListRow);
}

public sealed record GetPersonList(string? Search = null, Guid? HouseholdId = null, bool Deleted = false, int? Take = null) : IQuery<IReadOnlyList<PersonListRow>>
{
    public override string ToString() => nameof(GetPersonList);
}

[Handler]
public sealed class GetPersonListHandler(PersonService service) : IQueryHandler<GetPersonList, IReadOnlyList<PersonListRow>>
{
    public ValueTask<IReadOnlyList<PersonListRow>> HandleAsync(GetPersonList request, CancellationToken cancellationToken) =>
        service.ListAsync(request.Search, request.HouseholdId, request.Deleted, request.Take, cancellationToken);
}
