namespace Danka.NET.Presentation;

public interface IAppPreferences
{
    bool SkipSignIn { get; set; }
    string? LastWorkspaceDirectory { get; set; }
}
