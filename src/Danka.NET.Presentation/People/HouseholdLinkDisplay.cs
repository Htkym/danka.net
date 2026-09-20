using Danka.NET.Application.Ledger;

namespace Danka.NET.Presentation.People;

/// <summary>A display-only label for a person-household relation; its identifier stays out of the UI.</summary>
public sealed record HouseholdLinkDisplay(HouseholdRelationInput Input, string HouseholdName, int Number)
{
    public string Label => $"世帯 {Number}: {HouseholdName}";
}
