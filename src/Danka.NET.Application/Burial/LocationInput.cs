using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Burial;
public sealed record LocationInput(Guid BurialSiteId, Guid ParentId, LocationKind Kind, string NameRaw, string? CodeRaw = null, int SortOrder = 0)
{
    public override string ToString() => nameof(LocationInput);
}
