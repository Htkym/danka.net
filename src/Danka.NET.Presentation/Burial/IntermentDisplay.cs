using Danka.NET.Application.Burial;

namespace Danka.NET.Presentation.Burial;

/// <summary>An interment record with its resolved deceased name for display.</summary>
public sealed record IntermentDisplay(IntermentDetails Details, string DeceasedName);
