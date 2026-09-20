using Danka.NET.Domain.Dates;
namespace Danka.NET.Application.Burial;
public sealed record BurialRightInput(Guid BurialSpaceId, Guid? HouseholdId = null, Guid? HolderPersonId = null, Guid? ContactPersonId = null,
    string? ContactNoteRaw = null, HistoricalDate? KnownSince = null)
{
    public override string ToString() => nameof(BurialRightInput);
}
