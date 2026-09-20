using Danka.NET.Application.Ledger;

namespace Danka.NET.Presentation.Deceased;

/// <summary>A display-only deceased-person relation whose identifier remains internal.</summary>
public sealed record DeceasedPersonLinkDisplay(RelatedPersonInput Input, string PersonName, int Number)
{
    public string Label => $"関係者 {Number}: {PersonName}";
}
