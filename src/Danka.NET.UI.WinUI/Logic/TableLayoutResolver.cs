namespace Danka.NET.UI.WinUI;

internal sealed record TableColumnDef<T>(string Key, string Header, double DefaultWidth, Func<T, object?> Value,
    bool DefaultVisible = true, Func<T, IComparable?>? SortKey = null);

internal static class TableLayoutResolver
{
    public static TableColumnDef<T>[] Order<T>(TableColumnDef<T>[] definitions, TableLayout? saved)
    {
        if (saved?.ColumnOrder is not { Length: > 0 } order) return definitions;
        var remaining = definitions.ToDictionary(column => column.Key);
        var sorted = new List<TableColumnDef<T>>(definitions.Length);
        foreach (var key in order)
            if (key is not null && remaining.Remove(key, out var column)) sorted.Add(column);
        sorted.AddRange(definitions.Where(column => remaining.ContainsKey(column.Key)));
        return sorted.ToArray();
    }

    public static TableColumnDef<T>[] Resolve<T>(TableColumnDef<T>[] definitions, TableLayout? saved)
    {
        var visible = Order(definitions, saved).Where(column =>
            saved?.HiddenColumns is { } hidden ? !hidden.Contains(column.Key) : column.DefaultVisible).ToArray();
        return visible.Length == 0 ? [definitions[0]] : visible;
    }

    public static T[] Sort<T>(IReadOnlyList<T> rows, TableColumnDef<T> column, bool descending)
    {
        object? Key(T row) => column.SortKey is { } sort ? sort(row) : column.Value(row);
        int Compare(object? left, object? right)
        {
            if (left is null) return right is null ? 0 : 1;
            if (right is null) return -1;
            if (descending) (left, right) = (right, left);
            return left is string a && right is string b
                ? StringComparer.CurrentCultureIgnoreCase.Compare(a, b)
                : Comparer<object>.Default.Compare(left, right);
        }
        return rows.OrderBy(Key, Comparer<object?>.Create(Compare)).ToArray();
    }
}
