using Microsoft.UI.Reactor.Data;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Native = Microsoft.UI.Xaml.Controls;
using Advanced = Microsoft.UI.Reactor.Advanced.Factories;

namespace Danka.NET.UI.WinUI;

internal static partial class DankaUI
{
    internal readonly record struct StatusCell(string Text, bool Warning = false, string? Id = null, string? Name = null, string? Tip = null)
    {
        public Element Display() => Badge(Text, Warning);
    }

    public static Element Table<T>(string id, IReadOnlyList<T> rows, Func<T, string> key, Action<T> open,
        params (string Header, double Width, Func<T, object?> Value)[] columns) =>
        RecordTable(id, rows, key, open, null, columns);

    public static Element RecordTable<T>(string id, IReadOnlyList<T> rows, Func<T, string> key, Action<T> open,
        Func<T, Element>? expanded, params (string Header, double Width, Func<T, object?> Value)[] columns) =>
        Memo(_ => Component<TableView<T>, TableProps<T>>(new(id, rows, key, open, expanded, columns)), rows).WithKey(id);

    private sealed record TableProps<T>(string Id, IReadOnlyList<T> Rows, Func<T, string> Key, Action<T> Open,
        Func<T, Element>? Expanded, (string Header, double Width, Func<T, object?> Value)[] Columns);

    private sealed class TableView<T> : Component<TableProps<T>>
    {
        public override Element Render()
        {
            var source = UseMemo(() => new TableSource<T>(Props), Props.Rows);
            var (view, mounted) = UseState<Native.ScrollViewer?>(null);
            UseEffect(() =>
            {
                if (view is null) return static () => { };
                var total = Props.Rows.Count;
                var text = $"{total:N0} 件";
                var original = $"{total:N0} items";
                var plain = $"{total} items";
                void UpdateCount(object? sender, object args)
                {
                    if (view.Content is not Native.Border { Child: Native.Grid grid }) return;
                    var label = grid.Children.OfType<Native.TextBlock>().FirstOrDefault(t =>
                        t.Text == original || t.Text == plain || t.Text == text);
                    if (label is null) return;
                    view.LayoutUpdated -= UpdateCount;
                    label.Text = text;
                    AutomationProperties.SetName(label, text);
                    AutomationProperties.SetAutomationId(label, Props.Id + "-Count");
                }
                view.LayoutUpdated += UpdateCount;
                return () => view.LayoutUpdated -= UpdateCount;
            }, view, source);
            var columns = UseMemo(() => Props.Columns.Select(c =>
                Advanced.Column<T>(c.Header, c.Value, width: c.Width).Build()).ToArray(), source);
            var table = Advanced.DataGrid(source, columns, selectionMode: SelectionMode.Single,
                onSelectionChanged: keys =>
                {
                    if (keys.Count == 1 && source.ByKey.TryGetValue(keys.First().Value, out var row)) Props.Open(row);
                },
                headerTemplate: header =>
                {
                    var title = header.Column.Name;
                    var arrow = header.CurrentSort switch
                    {
                        SortDirection.Ascending => " ↑",
                        SortDirection.Descending => " ↓",
                        _ => ""
                    };
                    return Btn(Props.Id + "-Sort-" + title, title + arrow, header.ToggleSort)
                        .AutomationName(title + "を並べ替え" + arrow).SubtleButton().Padding(8, 4)
                        .HorizontalContentAlignment(HorizontalAlignment.Left).HAlign(HorizontalAlignment.Stretch);
                },
                rowHeight: 40, cellTemplate: cell =>
                {
                    if (cell.Value is StatusCell status)
                    {
                        if (cell.Column.Name != columns[0].Name) return status.Display();
                        var action = Button(status.Display(), () => Props.Open(cell.Row)).SubtleButton().Padding(4, 0)
                            .AutomationId(status.Id ?? Props.Id + "-" + cell.Key.Value).AutomationName(status.Name ?? "実行履歴の詳細");
                        return status.Tip is null ? action : action.ToolTip(status.Tip);
                    }
                    var text = cell.Value?.ToString() ?? "";
                    if (cell.Column.Name == columns[0].Name)
                    {
                        var id = Props.Id + "-" + cell.Key.Value;
                        var open = Btn(id, text.Length == 0 ? "詳細" : text, () => Props.Open(cell.Row))
                            .SubtleButton().Padding(4, 0).ToolTip(text);
                        return Props.Expanded is null ? open : open
                            .OnMount(button => button.Loaded += EnableDisclosure)
                            .OnUnmount(button =>
                            {
                                button.Loaded -= EnableDisclosure;
                                button.PreviewKeyDown -= ToggleOnEnter;
                            });
                    }
                    return TextBlock(text).FontSize(14).TextTrimming(TextTrimming.CharacterEllipsis)
                        .ToolTip(text).Set(block => Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(block, Microsoft.UI.Xaml.FontNumeralAlignment.Tabular));
                },
                emptyTemplate: Empty("該当する記録がありません。"),
                rowDetailTemplate: Props.Expanded is null ? null : (row, _) => Props.Expanded(row));
            var reduceMotion = UseReducedMotion();
            if (!reduceMotion) table = table.Transition(Transition.Enter(Transition.Fade), Curve.Ease(160, Easing.EaseOut));
            return ScrollViewer(table).Background(Theme.CardBackground).AutomationId(Props.Id)
                .AutomationName(string.Join("、", columns.Select(c => c.Name)))
                .OnMount(element => mounted((Native.ScrollViewer)element)) with
            {
                Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
                HorizontalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Enabled,
                VerticalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Disabled,
                VerticalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Disabled
            };
        }
    }

    private static void EnableDisclosure(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement button || button.Parent is not Native.Grid row || row.Children.FirstOrDefault() is not Native.TextBlock toggle ||
            Reconciler.GetElementTag(toggle)?.Modifiers?.OnTapped is null) return;
        AutomationProperties.SetAutomationId(toggle, AutomationProperties.GetAutomationId(button) + "-Expand");
        AutomationProperties.SetName(toggle, AutomationProperties.GetName(button) + "の関連記録を展開または折りたたむ");
        AutomationProperties.SetAcceleratorKey(button, "Ctrl+Enter");
        toggle.PointerPressed -= StopRowSelection;
        toggle.PointerPressed += StopRowSelection;
        button.PreviewKeyDown -= ToggleOnEnter;
        button.PreviewKeyDown += ToggleOnEnter;
    }

    private static void StopRowSelection(object sender, PointerRoutedEventArgs args) => args.Handled = true;

    private static void ToggleOnEnter(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter || !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) return;
        if (sender is FrameworkElement { Parent: Native.Grid row } && row.Children.FirstOrDefault() is Native.TextBlock toggle &&
            Reconciler.GetElementTag(toggle)?.Modifiers?.OnTapped is { } expand)
        {
            args.Handled = true;
            expand(toggle, new TappedRoutedEventArgs());
        }
    }

    private sealed class TableSource<T>(TableProps<T> props) : IDataSource<T>
    {
        private SortDescriptor[] previousSort = [];
        private IReadOnlyList<T> sorted = props.Rows;
        public Dictionary<string, T> ByKey { get; } = props.Rows.ToDictionary(props.Key);
        public DataSourceCapabilities Capabilities => DataSourceCapabilities.ServerSort | DataSourceCapabilities.ServerCount;
        public RowKey GetRowKey(T item) => props.Key(item);

        public Task<DataPage<T>> GetPageAsync(DataRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = int.TryParse(request.ContinuationToken, out var offset) ? offset : 0;
            if (!(request.Sort ?? Array.Empty<SortDescriptor>()).SequenceEqual(previousSort))
            {
                previousSort = request.Sort?.ToArray() ?? [];
                IEnumerable<T> rows = props.Rows;
                foreach (var sort in previousSort.Reverse())
                {
                    var column = props.Columns.First(c => c.Header == sort.Field);
                    object? Key(T row) => column.Value(row) switch
                    {
                        StatusCell status => status.Text,
                        var value => value
                    };
                    rows = sort.Direction == SortDirection.Ascending ? rows.OrderBy(Key) : rows.OrderByDescending(Key);
                }
                sorted = previousSort.Length == 0 ? props.Rows : rows.ToArray();
            }
            var page = sorted.Skip(start).Take(request.PageSize).ToArray();
            var end = start + page.Length;
            return Task.FromResult(new DataPage<T>(page, end < props.Rows.Count ? end.ToString() : null, props.Rows.Count));
        }
    }
}
