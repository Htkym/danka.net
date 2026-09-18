namespace Danka.NET.Domain.Records;

public sealed class AppUser : Entity
{
    public string LoginName { get; set; } = "";
    public string NormalizedLoginName { get; set; } = "";
    public string DisplayNameRaw { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.Viewer;
    public UserStatus Status { get; set; }
    public string CredentialHash { get; set; } = "";
    public int CredentialProfileVersion { get; set; } = 1;
    public int FailedAttemptCount { get; set; }
    public DateTimeOffset? LockoutUntilUtc { get; set; }
    public DateTimeOffset CredentialUpdatedAtUtc { get; set; }
    public long SecurityVersion { get; set; } = 1;
    public override string ToString() => nameof(AppUser);
}
