using Danka.NET.Domain.Records;
using Zendiator;

namespace Danka.NET.Application.Security;

public sealed record AuditConditions(string Time = "", DateOnly? From = null, DateOnly? To = null,
    ActorKind? ActorKind = null, Guid? ActorUserId = null, string Entity = "", string Action = "");

[Common.UseCaseErrors, ZenValidation.Zendiator.ValidateOrThrow(FailFast = true)]
public sealed record GetAuditEvents(long? BeforeSequence = null, int Limit = 50, AuditConditions? Conditions = null) :
    IQuery<IReadOnlyList<AuditEventDetails>>;

public sealed record AuditOptions(IReadOnlyList<string> Entities, IReadOnlyList<string> Actions);

public sealed record GetAuditOptions : IQuery<AuditOptions>;

[Handler]
public sealed class GetAuditOptionsHandler(AdminSecurityService service) : IQueryHandler<GetAuditOptions, AuditOptions>
{
    public ValueTask<AuditOptions> HandleAsync(GetAuditOptions request, CancellationToken cancellationToken) =>
        service.GetAuditOptionsAsync(cancellationToken);
}
