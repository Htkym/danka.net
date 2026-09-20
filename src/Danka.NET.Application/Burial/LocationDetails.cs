using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Burial;
public sealed record LocationDetails(Guid Id, long Revision, Guid BurialSiteId, Guid? ParentId, LocationKind Kind, string NameRaw, string? CodeRaw, int SortOrder)
{
    public override string ToString() => nameof(LocationDetails);
}
