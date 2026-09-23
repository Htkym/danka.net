using Zendiator;

namespace Danka.NET.Application.Security;

public sealed record GetAppUsers : IQuery<IReadOnlyList<AppUserDetails>>;
