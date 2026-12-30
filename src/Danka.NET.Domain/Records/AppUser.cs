using ZenMapper;

namespace Danka.NET.Domain.Records;

public sealed class AppUser : Entity
{
    public string LoginName { get; set; } = "";
    public string NormalizedLoginName { get; set; } = "";
    public string DisplayNameRaw { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.Viewer;
    public UserStatus Status { get; set; }
    [MapSensitive]
    public string CredentialHash { get; set; } = "";
    [MapSensitive]
    public int CredentialProfileVersion { get; set; } = 1;
    [MapSensitive]
    public int FailedAttemptCount { get; set; }
    [MapSensitive]
    public DateTimeOffset? LockoutUntilUtc { get; set; }
    [MapSensitive]
    public DateTimeOffset CredentialUpdatedAtUtc { get; set; }
    [MapSensitive]
    public long SecurityVersion { get; set; } = 1;
    public void RecordFailedAttempt(DateTimeOffset now)
    {
        FailedAttemptCount = LockoutUntilUtc is not null ? 1 : checked(FailedAttemptCount + 1);
        LockoutUntilUtc = FailedAttemptCount >= 5 ? now.AddMinutes(5) : null;
    }

    public override string ToString() => nameof(AppUser);
}
