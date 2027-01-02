using Danka.NET.Domain.Tables;

namespace Danka.NET.Application.Tables;

public sealed record TableTemplateDetails(Guid Id, long Revision, string NameRaw, string? DescriptionRaw,
    string? BuiltInKey, int SortOrder, TableTemplateDefinition Definition)
{
    public override string ToString() => nameof(TableTemplateDetails);
}
