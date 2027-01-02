using System.Text.Json;

namespace Danka.NET.UI.WinUI;

internal sealed class LocalAppPreferences
{
    private readonly string path;
    private Values values;
    public byte[]? Placement => values.Placement;
    public double PaneWidth => values.PaneWidth;
    public bool AutoSaveEnabled => values.AutoSaveEnabled;
    public Guid MemorialRuleId => values.MemorialRuleId;
    public TableLayout Table(string id) => values.Tables?.GetValueOrDefault(id) ?? new();
    public bool SkipSignIn { get; private set; }
    public string? LastWorkspaceDirectory { get; private set; }

    public LocalAppPreferences(string path)
    {
        this.path = Path.GetFullPath(path);
        values = Load(this.path);
        SkipSignIn = values.SkipSignIn;
        LastWorkspaceDirectory = values.LastWorkspaceDirectory;
    }

    public bool RefreshSkipSignIn() => SkipSignIn = Load(path).SkipSignIn;

    public bool TrySetSkipSignIn(bool enabled) => Save(current => current with { SkipSignIn = enabled });

    public bool TrySetAutoSaveEnabled(bool enabled) => Save(current => current with { AutoSaveEnabled = enabled });

    public bool RememberPlacement(byte[] placement) => Save(current => current with { Placement = placement });

    public bool RememberPane(double width) => double.IsFinite(width) && width >= 440 &&
        Save(current => current with { PaneWidth = width });

    public bool RememberRule(Guid rule) => Save(current => current with { MemorialRuleId = rule });

    public bool RememberSort(string id, string? column, bool descending) =>
        UpdateTable(id, layout => layout with { Sort = column, Descending = descending });

    public bool RememberColumnLayout(string id, string[] order, string[] hidden) =>
        UpdateTable(id, layout => layout with { ColumnOrder = order, HiddenColumns = hidden });

    public bool RememberColumn(string id, string column, double width) => TableLayout.Valid(width) && UpdateTable(id, layout =>
    {
        var columns = layout.Columns ?? [];
        columns[column] = width;
        return layout with { Columns = columns };
    });

    private bool UpdateTable(string id, Func<TableLayout, TableLayout> update) => Save(current =>
    {
        var tables = current.Tables ?? [];
        tables[id] = update(tables.GetValueOrDefault(id) ?? new());
        return current with { Tables = tables };
    });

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
            values = next;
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

    private sealed record Values(bool SkipSignIn = false, string? LastWorkspaceDirectory = null, byte[]? Placement = null,
        double PaneWidth = 468, Guid MemorialRuleId = default, Dictionary<string, TableLayout>? Tables = null,
        bool AutoSaveEnabled = true);
}

internal sealed record TableLayout(string? Sort = null, bool Descending = false, Dictionary<string, double>? Columns = null,
    string[]? ColumnOrder = null, string[]? HiddenColumns = null)
{
    public static bool Valid(double width) => width is >= 64 and <= 2048;

    public double Width(string column, double fallback) =>
        Columns?.TryGetValue(column, out var width) == true && Valid(width) ? width : fallback;
}
