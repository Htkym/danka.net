using Danka.NET.Application.Common;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;

namespace Danka.NET.UI.WinUI;

internal static partial class DankaUI
{
    public static TextBlockElement Label(string text, double size = 14, bool bold = false)
    {
        var label = TextBlock(text).FontFamily("Segoe UI Variable, Yu Gothic UI").FontSize(size).TextWrapping();
        return bold ? label.SemiBold() : label;
    }

    public static Element Badge(string text, bool warning = false) =>
        HStack(4, TextBlock(warning ? "\uE7BA" : "\uE946").FontFamily("Segoe Fluent Icons").FontSize(14)
                .Foreground(warning ? Theme.SystemCaution : Theme.SystemAttention).VAlign(VerticalAlignment.Center),
            Label(text, 12, true).VAlign(VerticalAlignment.Center)).VAlign(VerticalAlignment.Center);

    public static ButtonElement Btn(string id, string label, Action click, bool enabled = true, bool primary = false)
    {
        var button = Button(label, click).AutomationId(id).AutomationName(label).IsEnabled(enabled);
        return primary ? button.AccentButton().WithKey(id + "-primary") : button.WithKey(id);
    }

    public static TextBoxElement Field(string id, string label, string? value, Action<string> change, bool enabled = true) =>
        TextBox(value ?? "", text => { if (text != (value ?? "")) change(text); }, header: label)
            .AutomationId(id).AutomationName(label).IsEnabled(enabled).WithKey(id);

    public static PasswordBoxElement Secret(string id, string label, string value, Action<string> change, bool enabled = true) =>
        PasswordBox(value, change).Header(label).AutomationId(id).AutomationName(label).IsEnabled(enabled).WithKey(id);

    public static CheckBoxElement Check(string id, string label, bool value, Action<bool> change, bool enabled = true) =>
        CheckBox(value, change, label).AutomationId(id).AutomationName(label).IsEnabled(enabled).WithKey(id);

    public static ComboBoxElement Choice<T>(string id, string label, IReadOnlyList<T> items, T selected,
        Func<T, string> name, Action<T> change, bool enabled = true)
    {
        var index = -1;
        for (int i = 0; i < items.Count; i++)
            if (EqualityComparer<T>.Default.Equals(items[i], selected)) { index = i; break; }
        return ComboBox(items.Select(name).ToArray(), index, i =>
        {
            if (i >= 0 && i < items.Count && i != index) change(items[i]);
        }).Header(label).HAlign(HorizontalAlignment.Stretch).AutomationId(id).AutomationName(label).IsEnabled(enabled).WithKey(id);
    }

    public static FlexElement Toolbar(params Element?[] items) =>
        FlexRow(items) with { ColumnGap = 8, RowGap = 8, AlignItems = FlexAlign.FlexEnd, Wrap = FlexWrap.Wrap };

    public static Element Switcher(string id, string[] labels, int selected, Action<int> change) =>
        HStack(4, labels.Select((label, i) => Btn(id + i, label, () => { if (i != selected) change(i); }, primary: i == selected)
            .AutomationName(i == selected ? label + "（選択中）" : label).WithKey($"{id}{i}-{i == selected}")).ToArray());

    public static Element WithToolbar(Element bar, Element content) =>
        Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()], bar.Margin(bottom: 12), content.Grid(row: 1));

    public static Element Empty(string message, Element? action = null) =>
        VStack(12, Label(message, 16).Foreground(Theme.SecondaryText), action).Margin(24).Center();

    public static Element Search(string id, string value, Action<string> debounced, string placeholder = "検索") =>
        Component<SearchBox, SearchProps>(new(id, value, debounced, placeholder)).WithKey(id);

    private sealed record SearchProps(string Id, string Value, Action<string> Submit, string Placeholder);

    private sealed class SearchBox : Component<SearchProps>
    {
        public override Element Render()
        {
            var (text, setText) = UseState(Props.Value);
            UseEffect(() => setText(Props.Value), Props.Value);
            UseEffect(() =>
            {
                var delay = new CancellationTokenSource();
                async Task DebounceAsync()
                {
                    try
                    {
                        await Task.Delay(150, delay.Token);
                        if (!delay.IsCancellationRequested && text != Props.Value) Props.Submit(text);
                    }
                    catch (OperationCanceledException) when (delay.IsCancellationRequested) { }
                }
                _ = DebounceAsync();
                return () => { delay.Cancel(); delay.Dispose(); };
            }, text);
            return TextBox(text, setText, Props.Placeholder).Width(208).AutomationId(Props.Id)
                .AutomationName(Props.Placeholder).ToolTip("Ctrl+F").Set(box => box.Tag = "WorkspaceSearch");
        }
    }

    public static string ErrorMessage(Exception error) => error switch
    {
        UseCaseException known => known.Message,
        OperationCanceledException => "操作を取り消しました。",
        _ => "処理が完了しませんでした。入力を確認して再度お試しください。"
    };
}
