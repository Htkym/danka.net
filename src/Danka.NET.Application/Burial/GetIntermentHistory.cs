using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Zendiator;

namespace Danka.NET.Application.Burial;

public sealed record IntermentHistoryItem(Guid Id, Guid? PredecessorId, Guid? CorrectsRecordId, string Site, Guid SpaceId,
    string SpaceCode, bool SpaceDeleted, EntryKind EntryKind, IntermentKind IntermentKind, CurrentRecordStatus Status,
    HistoricalDate? Date, HistoricalDate? EndedOn)
{
    public override string ToString() => nameof(IntermentHistoryItem);
}

public sealed record GetIntermentHistory(Guid DeceasedRecordId) : IQuery<IReadOnlyList<IntermentHistoryItem>>
{
    public override string ToString() => nameof(GetIntermentHistory);
}

[Handler]
public sealed class GetIntermentHistoryHandler(BurialService service) : IQueryHandler<GetIntermentHistory, IReadOnlyList<IntermentHistoryItem>>
{
    public ValueTask<IReadOnlyList<IntermentHistoryItem>> HandleAsync(GetIntermentHistory request, CancellationToken cancellationToken) =>
        service.HistoryAsync(request.DeceasedRecordId, cancellationToken);
}
