using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class LocalAppPreferencesTests
{
    [Fact]
    public void FailedWriteCannotClaimAutomaticSignInWasDisabled()
    {
        var folder = Directory.CreateTempSubdirectory("danka-preferences-");
        try
        {
            var path = Path.Combine(folder.FullName, "preferences.json");
            var preferences = new LocalAppPreferences(path);
            Assert.True(preferences.RememberWorkspace("架空寺"));
            Assert.True(preferences.TrySetSkipSignIn(true));
            File.Move(path, path + ".original");
            Directory.CreateDirectory(path);
            Assert.False(preferences.TrySetSkipSignIn(false));
            Assert.True(preferences.SkipSignIn);
            Directory.Delete(path);
            File.Move(path + ".original", path);
            Assert.True(new LocalAppPreferences(path).SkipSignIn);
            Assert.True(preferences.TrySetSkipSignIn(false));
            var reopened = new LocalAppPreferences(path);
            Assert.False(reopened.SkipSignIn);
            Assert.Equal("架空寺", reopened.LastWorkspaceDirectory);
        }
        finally { folder.Delete(true); }
    }
}
