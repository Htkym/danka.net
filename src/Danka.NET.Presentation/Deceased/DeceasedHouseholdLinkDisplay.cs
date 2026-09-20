using Danka.NET.Application.Ledger;

namespace Danka.NET.Presentation.Deceased;

/// <summary>A display-only deceased-household relation whose identifier remains internal.</summary>
public sealed record DeceasedHouseholdLinkDisplay(HouseholdRelationInput Input, string HouseholdName, int Number)
{
    public string Label => $"世帯 {Number}: {HouseholdName}";
}
