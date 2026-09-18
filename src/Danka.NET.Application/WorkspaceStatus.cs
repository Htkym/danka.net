namespace Danka.NET.Application;

/// <summary>The application owns readiness; UI state never grants data access.</summary>
public sealed record WorkspaceStatus(bool CanUseBusinessFeatures, string Description);
