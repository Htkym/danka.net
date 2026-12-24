using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class LocalAppPreferencesTests
{
    [Fact]
    public void RememberingAnotherWorkspaceCannotRestoreRevokedAutomaticSignIn()
    {
        var folder = Directory.CreateTempSubdirectory("danka-preferences-");
        try
        {
            var path = Path.Combine(folder.FullName, "preferences.json");
            var first = new LocalAppPreferences(path);
            Assert.True(first.RememberWorkspace("架空寺甲"));
            Assert.True(first.TrySetSkipSignIn(true));
            var second = new LocalAppPreferences(path);
            Assert.True(second.SkipSignIn);

            Assert.True(first.TrySetSkipSignIn(false));
            Assert.True(second.RememberWorkspace("架空寺乙"));
            Assert.False(second.SkipSignIn);
            Assert.False(new LocalAppPreferences(path).SkipSignIn);
            Assert.True(first.TrySetSkipSignIn(true));
            Assert.True(second.RefreshSkipSignIn());
            Assert.True(first.TrySetSkipSignIn(false));
            Assert.False(second.RefreshSkipSignIn());
            Assert.Equal("架空寺甲", first.LastWorkspaceDirectory);
            Assert.Equal("架空寺乙", new LocalAppPreferences(path).LastWorkspaceDirectory);
        }
        finally { folder.Delete(true); }
    }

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
