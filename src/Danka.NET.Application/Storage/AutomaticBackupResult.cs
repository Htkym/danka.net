namespace Danka.NET.Application.Storage;

public sealed record AutomaticBackupResult(AutomaticBackupState State, DateTimeOffset? LastSuccessfulAtUtc = null, string? ErrorCode = null)
{
    public const string DestinationUnavailable = "BACKUP_DESTINATION_UNAVAILABLE";
}
