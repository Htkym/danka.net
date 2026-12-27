namespace Danka.NET.Domain.Records;

public sealed class DayScheduleRule : Entity
{
    public int Version { get; set; }
    public bool IncludeDeathDay { get; set; }
    public int ObonMonth { get; set; }
    public int ObonDay { get; set; }
    public bool ObonAfterFortyNine { get; set; }
    public Guid ConfirmedByUserId { get; set; }
    public DateTimeOffset ConfirmedAtUtc { get; set; }
    public string ConfirmationNoteRaw { get; set; } = "";
}
