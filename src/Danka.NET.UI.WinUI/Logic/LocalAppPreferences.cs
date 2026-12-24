using System.Text.Json;

namespace Danka.NET.UI.WinUI;

internal sealed class LocalAppPreferences
{
    private readonly string path;
    public bool SkipSignIn { get; private set; }
    public string? LastWorkspaceDirectory { get; private set; }

    public LocalAppPreferences(string? path = null)
    {
        this.path = Path.GetFullPath(path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Danka.NET", "preferences.json"));
        (SkipSignIn, LastWorkspaceDirectory) = Load(this.path);
    }

    public bool RefreshSkipSignIn() => SkipSignIn = Load(path).SkipSignIn;

    public bool TrySetSkipSignIn(bool enabled) => Save(current => current with { SkipSignIn = enabled });

    public bool RememberWorkspace(string directory)
    {
        LastWorkspaceDirectory = directory;
        return Save(current => current with { LastWorkspaceDirectory = directory });
    }

    private static Values Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Values>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    private bool Save(Func<Values, Values> update)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var writer = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, 1, FileOptions.DeleteOnClose);
            var next = update(Load(path));
            File.WriteAllText(temporary, JsonSerializer.Serialize(next));
            File.Move(temporary, path, overwrite: true);
            SkipSignIn = next.SkipSignIn;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    private sealed record Values(bool SkipSignIn = false, string? LastWorkspaceDirectory = null);
}
