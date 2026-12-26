using Danka.NET.Application.Burial;
using Danka.NET.Domain.Dates;
using Zendiator;

namespace Danka.NET.Application.Ledger;

public sealed record DeathMembership(Guid HouseholdId, long Revision, string NameRaw, string? RelationshipRaw, bool IsRepresentative)
{
    public override string ToString() => nameof(DeathMembership);
}

public sealed record DeathSubject(Guid PersonId, long Revision, string NameRaw, string? ReadingRaw, HistoricalDate? BirthDate,
    string? DharmaNameRaw, string? DharmaReadingRaw, IReadOnlyList<DeathMembership> Memberships)
{
    public override string ToString() => nameof(DeathSubject);
}

public sealed record GetDeathSubject(Guid PersonId) : IQuery<DeathSubject>;

[Handler]
public sealed class GetDeathSubjectHandler(DeceasedService service) : IQueryHandler<GetDeathSubject, DeathSubject>
{
    public ValueTask<DeathSubject> HandleAsync(GetDeathSubject request, CancellationToken cancellationToken) =>
        service.DeathSubjectAsync(request.PersonId, cancellationToken);
}

public sealed record RepresentativeChange(Guid HouseholdId, long ExpectedRevision, Guid PersonId);

public sealed record RegisterDeath(SaveDeceased Record, long ExpectedPersonRevision, IReadOnlyList<RepresentativeChange> Replacements,
    BurialPlacement? Interment = null) : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(RegisterDeath);
}

[Handler]
public sealed class RegisterDeathHandler(DeceasedService service) : ICommandHandler<RegisterDeath, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(RegisterDeath request, CancellationToken cancellationToken) =>
        service.RegisterDeathAsync(request, cancellationToken);
}
