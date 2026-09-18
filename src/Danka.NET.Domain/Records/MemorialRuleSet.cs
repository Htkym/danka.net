using Danka.NET.Domain.Memorial;

namespace Danka.NET.Domain.Records;

public sealed class MemorialRuleSet : Entity
{
    public string RuleSetCode { get; set; } = "";
    public int Version { get; set; }
    public string NameRaw { get; set; } = "";
    public int EffectiveFromTargetYear { get; set; }
    public int? EffectiveToTargetYear { get; set; }
    public RuleSetStatus Status { get; set; }
    public LeapDayPolicy LeapDayPolicy { get; set; }
    public Guid? ConfirmedByUserId { get; set; }
    public DateTimeOffset? ConfirmedAtUtc { get; set; }
    public string? ConfirmationNoteRaw { get; set; }
}
