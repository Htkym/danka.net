using System.Text.Json;
using Danka.NET.Presentation;

namespace Danka.NET.UI.WinUI;

public sealed class LocalAppPreferences : IAppPreferences
{
    private readonly string _path;
    private Values _values;

    public LocalAppPreferences(string? path = null)
    {
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Danka.NET", "preferences.json");
        _values = Load(_path);
    }

    public bool SkipSignIn
    {
        get => _values.SkipSignIn;
        set { _values = _values with { SkipSignIn = value }; Save(); }
    }

    public string? LastWorkspaceDirectory
    {
        get => _values.LastWorkspaceDirectory;
        set { _values = _values with { LastWorkspaceDirectory = value }; Save(); }
    }

    private static Values Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Values>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_values));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private sealed record Values(bool SkipSignIn = false, string? LastWorkspaceDirectory = null);
}
