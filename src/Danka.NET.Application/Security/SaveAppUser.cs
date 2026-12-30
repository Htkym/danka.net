using Danka.NET.Domain.Records;
using System.Text.Json.Serialization;
using Zendiator;

namespace Danka.NET.Application.Security;

/// <summary>The password must only be passed to AdminSecurityService, never WorkspaceExecutor.</summary>
[Common.UseCaseErrors, ZenValidation.Zendiator.ValidateOrThrow(FailFast = true)]
public sealed class SaveAppUser(Guid operationId, Guid id, long expectedRevision, string loginName,
    string displayName, UserRole role, UserStatus status, string? password, string reason) : ICommand<AppUserDetails>
{
    public Guid OperationId { get; } = operationId;
    public Guid Id { get; } = id;
    public long ExpectedRevision { get; } = expectedRevision;
    public string LoginName { get; } = loginName;
    public string DisplayName { get; } = displayName;
    public UserRole Role { get; } = role;
    public UserStatus Status { get; } = status;
    [JsonIgnore]
    public string? Password { get; } = password;
    public string Reason { get; } = reason;
    public override string ToString() => nameof(SaveAppUser);
}
