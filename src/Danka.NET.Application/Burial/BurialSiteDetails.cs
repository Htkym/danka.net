namespace Danka.NET.Application.Burial;
public sealed record BurialSiteDetails(Guid Id, long Revision, BurialSiteInput Input, Guid RootNodeId)
{
    public override string ToString() => nameof(BurialSiteDetails);
}
