using Zendiator;

namespace Danka.NET.Application.Security;

public sealed record GetAuditEvents(long? BeforeSequence = null, int Limit = 50) : IQuery<IReadOnlyList<AuditEventDetails>>;
