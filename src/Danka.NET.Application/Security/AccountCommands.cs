using System.Text.Json.Serialization;
using Zendiator;

namespace Danka.NET.Application.Security;

public sealed record ChangeOwnPassword(Guid OperationId, [property: JsonIgnore] string CurrentPassword,
    [property: JsonIgnore] string NewPassword) : ICommand<long>
{
    public override string ToString() => nameof(ChangeOwnPassword);
}

[Handler]
public sealed class ChangeOwnPasswordHandler(AdminSecurityService service) : ICommandHandler<ChangeOwnPassword, long>
{
    public ValueTask<long> HandleAsync(ChangeOwnPassword request, CancellationToken cancellationToken) =>
        service.ChangeOwnPasswordAsync(request, cancellationToken);
}

public sealed record UnlockAppUser(Guid OperationId, Guid UserId, long ExpectedRevision, string Reason) : ICommand<AppUserDetails>
{
    public override string ToString() => nameof(UnlockAppUser);
}

[Handler]
public sealed class UnlockAppUserHandler(AdminSecurityService service) : ICommandHandler<UnlockAppUser, AppUserDetails>
{
    public ValueTask<AppUserDetails> HandleAsync(UnlockAppUser request, CancellationToken cancellationToken) =>
        service.UnlockAsync(request, cancellationToken);
}
