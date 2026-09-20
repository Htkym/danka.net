using Danka.NET.Application.Burial;

namespace Danka.NET.Presentation.Burial;

/// <summary>A burial-right record with resolved ledger names for display.</summary>
public sealed record BurialRightDisplay(BurialRightDetails Details, string HouseholdName, string HolderName, string ContactName);
