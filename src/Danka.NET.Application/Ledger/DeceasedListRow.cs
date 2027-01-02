using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record DeceasedListRow(Guid Id, long Revision, bool IsDeleted, string SecularNameRaw, string? SecularReadingRaw, string? DharmaNameRaw, string? DeathDateRaw, int? DeathYear, Danka.NET.Domain.Dates.VerificationStatus VerificationStatus, string? RecordedAgeLabel, string? RecordedAgeText, int HouseholdCount)
{
    public Guid PersonId { get; init; }
    public string? DharmaReadingRaw { get; init; }
    public string Households { get; init; } = "";
    public string? BirthDateRaw { get; init; }
    public string? NoteRaw { get; init; }
    public override string ToString() => nameof(DeceasedListRow);
}

public sealed record GetDeceasedList(string? Search = null, Guid? HouseholdId = null, bool Deleted = false, int? Take = null) : IQuery<IReadOnlyList<DeceasedListRow>>
{
    public override string ToString() => nameof(GetDeceasedList);
}

[Handler]
public sealed class GetDeceasedListHandler(DeceasedService service) : IQueryHandler<GetDeceasedList, IReadOnlyList<DeceasedListRow>>
{
    public ValueTask<IReadOnlyList<DeceasedListRow>> HandleAsync(GetDeceasedList request, CancellationToken cancellationToken) =>
        service.ListAsync(request.Search, request.HouseholdId, request.Deleted, request.Take, cancellationToken);
}
