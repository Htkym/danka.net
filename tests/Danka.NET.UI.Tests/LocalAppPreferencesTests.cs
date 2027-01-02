using CsCheck;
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
    public void DifferentWindowsMergeLayoutUpdatesWithoutRestoringRevokedLoginOrOverwritingOtherTables()
    {
        var folder = Directory.CreateTempSubdirectory("danka-layout-");
        try
        {
            var path = Path.Combine(folder.FullName, "preferences.json");
            File.WriteAllText(path, """{"SkipSignIn":true,"LastWorkspaceDirectory":"架空寺"}""");
            var first = new LocalAppPreferences(path);
            var second = new LocalAppPreferences(path);
            Assert.True(first.TrySetSkipSignIn(false));
            Assert.True(second.RememberPlacement([1, 2, 3]));
            Assert.True(first.AutoSaveEnabled);
            Assert.True(first.RememberPane(620));
            Assert.True(second.TrySetAutoSaveEnabled(false));
            Assert.True(first.RememberColumnLayout("households", ["Address", "DisplayName"], ["Phone"]));
            Assert.True(second.RememberSort("people", "読み", true));
            Assert.True(first.RememberColumn("people", "氏名", 224));
            Assert.False(first.RememberColumn("people", "氏名", double.NaN));
            Assert.True(second.RememberColumn("people", "電話", 168));
            Assert.True(first.RememberSort("sites", "区画", false));
            var rule = Guid.NewGuid();
            Assert.True(second.RememberRule(rule));

            var reopened = new LocalAppPreferences(path);
            Assert.False(reopened.SkipSignIn);
            Assert.Equal("架空寺", reopened.LastWorkspaceDirectory);
            Assert.Equal(new byte[] { 1, 2, 3 }, reopened.Placement);
            Assert.Equal(620, reopened.PaneWidth);
            Assert.False(reopened.AutoSaveEnabled);
            Assert.Equal(new[] { "Address", "DisplayName" }, reopened.Table("households").ColumnOrder);
            Assert.Equal(new[] { "Phone" }, reopened.Table("households").HiddenColumns);
            Assert.Equal(rule, reopened.MemorialRuleId);
            var people = reopened.Table("people");
            Assert.Equal("読み", people.Sort);
            Assert.True(people.Descending);
            Assert.Equal(224, people.Width("氏名", 120));
            Assert.Equal(168, people.Width("電話", 100));
            Assert.Equal(100, reopened.Table("sites").Width("氏名", 100));
            Assert.Equal("区画", reopened.Table("sites").Sort);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void LastValidWidthWinsPerColumnWhenEitherWindowWritesAfterLoginRevocation()
    {
        var update = Gen.Select(Gen.Bool, Gen.Bool, Gen.Int[0, 2600]);
        update.Array[1, 12].Sample(updates =>
        {
            var folder = Directory.CreateTempSubdirectory("danka-columns-");
            try
            {
                var path = Path.Combine(folder.FullName, "preferences.json");
                var first = new LocalAppPreferences(path);
                Assert.True(first.TrySetSkipSignIn(true));
                var second = new LocalAppPreferences(path);
                Assert.True(first.TrySetSkipSignIn(false));
                foreach (var (window, name, width) in updates)
                    (window ? first : second).RememberColumn("ledger", name ? "氏名" : "電話", width);

                var reopened = new LocalAppPreferences(path);
                Assert.False(reopened.SkipSignIn);
                double Expected(bool name) => updates.Where(u => u.Item2 == name && u.Item3 is >= 64 and <= 2048)
                    .Select(u => u.Item3).LastOrDefault(144);
                Assert.Equal(Expected(true), reopened.Table("ledger").Width("氏名", 144));
                Assert.Equal(Expected(false), reopened.Table("ledger").Width("電話", 144));
            }
            finally { folder.Delete(true); }
        }, iter: 32);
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
