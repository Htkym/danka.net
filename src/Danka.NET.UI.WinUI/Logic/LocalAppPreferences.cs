using System.Text.Json;

namespace Danka.NET.UI.WinUI;

internal sealed class LocalAppPreferences
{
    private readonly string path;
    private Values values;

    public LocalAppPreferences(string? path = null)
    {
        this.path = Path.GetFullPath(path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Danka.NET", "preferences.json"));
        values = Load(this.path);
    }

    public bool SkipSignIn => values.SkipSignIn;
    public string? LastWorkspaceDirectory => values.LastWorkspaceDirectory;

    public bool TrySetSkipSignIn(bool enabled)
    {
        var next = values with { SkipSignIn = enabled };
        if (!Save(next)) return false;
        values = next;
        return true;
    }

    public bool RememberWorkspace(string directory)
    {
        values = values with { LastWorkspaceDirectory = directory };
        return Save(values);
    }

    private static Values Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Values>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    private bool Save(Values next)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(next));
            File.Move(temporary, path, overwrite: true);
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
