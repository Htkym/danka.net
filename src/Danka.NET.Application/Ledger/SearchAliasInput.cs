using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Ledger;

public sealed record SearchAliasInput(Guid Id, AliasKind Kind, string TextRaw, string? ReadingRaw = null)
{
    public override string ToString() => nameof(SearchAliasInput);
}
