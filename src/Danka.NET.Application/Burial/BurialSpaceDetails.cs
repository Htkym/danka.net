namespace Danka.NET.Application.Burial;
public sealed record BurialSpaceDetails(Guid Id, long Revision, BurialSpaceInput Input, Guid? CheckedByUserId, DateTimeOffset? CheckedAtUtc, bool IsDeleted,
    IReadOnlyList<BurialRightDetails> Rights, IReadOnlyList<IntermentDetails> Interments, MemorialTabletDetails? Tablet = null)
{
    public override string ToString() => nameof(BurialSpaceDetails);
}
