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
    public static readonly Context<LocalAppPreferences?> TablePreferences = new(null);

    internal readonly record struct StatusCell(string Text, bool Warning = false, string? Id = null, string? Name = null, string? Tip = null)
    {
        public Element Display() => Badge(Text, Warning);
    }

    public static Element Table<T>(string id, IReadOnlyList<T> rows, Func<T, string> key, Action<T> open,
        params (string Header, double Width, Func<T, object?> Value)[] columns) =>
        RecordTable(id, rows, key, open, null, columns);

    public static Element RecordTable<T>(string id, IReadOnlyList<T> rows, Func<T, string> key, Action<T> open,
        Func<T, Element>? expanded, params (string Header, double Width, Func<T, object?> Value)[] columns) =>
        RecordTable(id, rows, key, open, expanded, columns.Select(c =>
            new TableColumnDef<T>(c.Header, c.Header, c.Width, c.Value, SortKey: row => c.Value(row) switch
            {
                StatusCell status => status.Text,
                IComparable value => value,
                _ => null
            })).ToArray());

    public static Element RecordTable<T>(string id, IReadOnlyList<T> rows, Func<T, string> key, Action<T> open,
        Func<T, Element>? expanded, TableColumnDef<T>[] visible)
    {
        var signature = string.Join(',', visible.Select(c => c.Key));
        return Memo(_ => Component<TableView<T>, TableProps<T>>(new(id, rows, key, open, expanded, visible)),
            (rows, signature)).WithKey($"{id}:{signature}");
    }

    private sealed record TableProps<T>(string Id, IReadOnlyList<T> Rows, Func<T, string> Key, Action<T> Open,
        Func<T, Element>? Expanded, TableColumnDef<T>[] Columns);

    private sealed class TableView<T> : Component<TableProps<T>>
    {
        private (string Header, double Origin, double Width)? resizing;
        private readonly Dictionary<string, double> widths = [];

        public override Element Render()
        {
            var preferences = UseContext(TablePreferences);
            var id = Props.Id.StartsWith("Group", StringComparison.Ordinal) ? "HouseholdsGrid" : Props.Id;
            var layout = preferences?.Table(id) ?? new TableLayout();
            var source = UseMemo(() => new TableSource<T>(Props, layout), Props.Rows);
            double Width(string title)
            {
                var definition = Props.Columns.First(c => c.Header == title);
                return widths.GetValueOrDefault(title,
                    layout.Width(definition.Key, layout.Width(title, definition.DefaultWidth)));
            }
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
                Advanced.Column<T>(c.Header, c.Value, width: Width(c.Header)).Build()).ToArray(), source);
            var table = Advanced.DataGrid(source, columns, selectionMode: SelectionMode.Single,
                onSelectionChanged: keys =>
                {
                    if (keys.Count == 1 && source.ByKey.TryGetValue(keys.First().Value, out var row)) Props.Open(row);
                },
                headerTemplate: header =>
                {
                    var title = header.Column.Name;
                    var key = Props.Columns.First(c => c.Header == title).Key;
                    var arrow = source.Column != title ? "" : source.Descending ? " ↓" : " ↑";
                    void Sort()
                    {
                        source.ToggleSort(title);
                        header.ToggleSort();
                        preferences?.RememberSort(id, source.Column is null ? null : key, source.Descending);
                    }
                    void Resize(double value, bool save)
                    {
                        var width = Math.Clamp(value, 64, 2048);
                        widths[title] = width;
                        header.Resize(width);
                        if (save) preferences?.RememberColumn(id, key, width);
                    }
                    var button = Btn(Props.Id + "-Sort-" + title, title + arrow, Sort)
                        .AutomationName(title + "を並べ替え" + arrow).SubtleButton().Padding(8, 4)
                        .ToolTip("並べ替え。Ctrl＋左右キーで列幅を調整")
                        .OnKeyDown((_, e) =>
                        {
                            if (e.Key is not (VirtualKey.Left or VirtualKey.Right) || !ControlHeld()) return;
                            e.Handled = true;
                            Resize(Width(title) + (e.Key == VirtualKey.Right ? 8 : -8), true);
                        })
                        .HorizontalContentAlignment(HorizontalAlignment.Left).HAlign(HorizontalAlignment.Stretch);
                    var grip = Border(Border(null).Width(1).Background(Theme.DividerStroke))
                        .Background(Theme.SubtleFill).Width(8).ToolTip("ドラッグで列幅を調整")
                        .AutomationId(Props.Id + "-Resize-" + title).AutomationName(title + "の列幅を調整")
                        .OnPointerPressed((sender, e) =>
                        {
                            if (sender is not UIElement element || !element.CapturePointer(e.Pointer)) return;
                            resizing = (title, e.GetCurrentPoint(null).Position.X, Width(title));
                            e.Handled = true;
                        })
                        .OnPointerMoved((_, e) =>
                        {
                            if (resizing is not { } drag || drag.Header != title || !e.Pointer.IsInContact) return;
                            Resize(drag.Width + e.GetCurrentPoint(null).Position.X - drag.Origin, false);
                            e.Handled = true;
                        })
                        .OnPointerCaptureLost((_, _) =>
                        {
                            if (resizing?.Header != title) return;
                            resizing = null;
                            preferences?.RememberColumn(id, key, Width(title));
                        });
                    return Grid([GridSize.Star(), GridSize.Px(8)], [GridSize.Star()], button, grip.Grid(column: 1));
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
            table = table with { Props = table.Props with { AllowColumnResize = false } };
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

    private static bool ControlHeld() => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private static void ToggleOnEnter(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter || !ControlHeld()) return;
        if (sender is FrameworkElement { Parent: Native.Grid row } && row.Children.FirstOrDefault() is Native.TextBlock toggle &&
            Reconciler.GetElementTag(toggle)?.Modifiers?.OnTapped is { } expand)
        {
            args.Handled = true;
            expand(toggle, new TappedRoutedEventArgs());
        }
    }

    private sealed class TableSource<T>(TableProps<T> props, TableLayout layout) : IDataSource<T>
    {
        private IReadOnlyList<T>? sorted;
        public string? Column { get; private set; } = props.Columns.FirstOrDefault(c => c.Key == layout.Sort || c.Header == layout.Sort)?.Header;
        public bool Descending { get; private set; } = layout.Descending;
        public Dictionary<string, T> ByKey { get; } = props.Rows.ToDictionary(props.Key);
        public DataSourceCapabilities Capabilities => DataSourceCapabilities.ServerSort | DataSourceCapabilities.ServerCount;
        public RowKey GetRowKey(T item) => props.Key(item);

        public void ToggleSort(string title)
        {
            var active = Column == title;
            Column = active && Descending ? null : title;
            Descending = active && !Descending;
            sorted = null;
        }

        private IReadOnlyList<T> Sort() => props.Columns.FirstOrDefault(c => c.Header == Column) is { } column
            ? TableLayoutResolver.Sort(props.Rows, column, Descending)
            : props.Rows;

        public Task<DataPage<T>> GetPageAsync(DataRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = int.TryParse(request.ContinuationToken, out var offset) ? offset : 0;
            var page = (sorted ??= Sort()).Skip(start).Take(request.PageSize).ToArray();
            var end = start + page.Length;
            return Task.FromResult(new DataPage<T>(page, end < props.Rows.Count ? end.ToString() : null, props.Rows.Count));
        }
    }
}
