using System.Reflection;
using Danka.NET.Application.Common;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Native = Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

internal static partial class DankaUI
{
    private static readonly string Version = typeof(DankaUI).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    public static Element Guide() =>
        HyperlinkButton($"ガイド　v{Version}", new Uri("https://htkym.github.io/danka.net/"))
            .AutomationId("UserGuide").AutomationName($"利用者ガイド　バージョン {Version}")
            .ToolTip("利用者ガイドをブラウザーで開く");

    public static TextBlockElement Label(string text, double size = 14, bool bold = false)
    {
        var label = TextBlock(text).FontFamily("Segoe UI Variable, Yu Gothic UI").FontSize(size).TextWrapping();
        return bold ? label.SemiBold() : label;
    }

    public static Element Badge(string text, bool warning = false) =>
        HStack(4, TextBlock(warning ? "\uE7BA" : "\uE946").FontFamily("Segoe Fluent Icons").FontSize(14)
                .Foreground(warning ? Theme.SystemCaution : Theme.SystemAttention).VAlign(VerticalAlignment.Center),
            Label(text, 12, true).VAlign(VerticalAlignment.Center)).VAlign(VerticalAlignment.Center);

    public static Element SelectedValue(string id, string label, string value) =>
        Label($"✓ {label}　{value}", 15, true).Foreground(Theme.AccentText)
            .AutomationId(id + "Selected").AutomationName($"{label}　{value}（選択中）");

    public static ButtonElement Btn(string id, string label, Action click, bool enabled = true, bool? primary = null)
    {
        var button = Button(label, click).AutomationId(id).AutomationName(label).IsEnabled(enabled);
        if (primary is { } accent)
            button = button.Set(control =>
            {
                if (accent) control.Style = (Style)Microsoft.UI.Xaml.Application.Current.Resources["AccentButtonStyle"];
                else control.ClearValue(FrameworkElement.StyleProperty);
            });
        return button.WithKey(id);
    }

    public static Element Field(string id, string label, string? value, Action<string> change, bool enabled = true, string? placeholder = null,
        bool japanese = true) =>
        TextInput(value ?? "", change, header: label, placeholder: placeholder, japanese: japanese)
            .AutomationId(id).AutomationName(label).IsEnabled(enabled).WithKey(id);

    public static Element NameField(string id, string label, string? value, Action<string> change,
        Action<Func<string?, string?>> suggest, bool enabled = true) =>
        TextInput(value ?? "", change, header: label, suggest: suggest)
            .AutomationId(id).AutomationName(label).IsEnabled(enabled).WithKey(id);

    public static (Element Name, Element Reading) NameInputs(string id, string label, string name, Action<string> change,
        string? reading, Action<Func<string?, string?>> updateReading, bool enabled)
    {
        Native.TextBox? target = null;
        void ChangeReading(string text) => updateReading(_ => text.Length == 0 ? null : text);
        var value = NameField(id + "Name", label, name, change, suggest =>
        {
            string? next = null;
            updateReading(current => next = suggest(current));
            if (next is null || target is not { Tag: InputHandler handler } box || handler.Change != ChangeReading || box.Text == next) return;
            box.Tag = null;
            try { box.Text = next; }
            finally { box.Tag = handler; }
        }, enabled);
        var phonetic = TextInput(reading ?? "", ChangeReading,
                header: "読み", capture: box => target = box)
            .AutomationId(id + "Reading").AutomationName("読み").IsEnabled(enabled).WithKey(id + "Reading");
        return (value, phonetic);
    }

    internal static ImeCompositionTracker EditingComposition { get; } = new();

    private sealed record InputHandler(Action<string> Change, bool Search, ImeReading? Ime, Action<Func<string?, string?>>? Suggest, bool Japanese);

    public static bool IsSearchField(Native.TextBox input) => input.Tag is InputHandler { Search: true };

    private static Native.TextBox CreateTextBox()
    {
        var input = new Native.TextBox();
        input.GotFocus += static (sender, args) =>
        {
            if (ReferenceEquals(sender, args.OriginalSource) && sender is Native.TextBox { Tag: InputHandler handler })
                JapaneseInput.SetOpen(handler.Japanese);
        };
        Windows.Foundation.Rect viewport = default;
        input.EffectiveViewportChanged += (_, args) => viewport = args.EffectiveViewport;
        input.Unloaded += (_, _) => viewport = default;
        input.BringIntoViewRequested += (sender, args) =>
        {
            if (sender is Native.TextBox box && ReferenceEquals(box, args.TargetElement) &&
                viewport.Left <= 0 && viewport.Top <= 0 &&
                viewport.Right >= box.ActualWidth && viewport.Bottom >= box.ActualHeight)
                args.Handled = true;
        };
        return input;
    }

    private static Element TextInput(string value, Action<string> change, string? header = null, string? placeholder = null,
        Action<Func<string?, string?>>? suggest = null, Action<Native.TextBox>? capture = null, bool japanese = true) =>
        XamlHost(CreateTextBox, element =>
        {
            var box = (Native.TextBox)element;
            capture?.Invoke(box);
            box.Header = header;
            box.PlaceholderText = placeholder ?? "";
            if (box.Text != value && !EditingComposition.IsComposingIn(box))
            {
                box.Tag = null;
                box.Text = value;
            }
            var ime = suggest is null ? null : (box.Tag as InputHandler)?.Ime ?? new ImeReading();
            box.Tag = new InputHandler(change, header is null && placeholder is not null, ime, suggest, japanese);
        }, nameof(TextInput)).OnMount(element =>
        {
            var box = (Native.TextBox)element;
            box.TextChanging += ApplyInput;
            box.TextCompositionStarted += StartReading;
            box.TextCompositionChanged += TrackReading;
            box.TextCompositionEnded += CompleteReading;
            box.LostFocus += InputLostFocus;
            box.Unloaded += InputUnloaded;
        })
            .OnUnmount(element =>
            {
                var box = (Native.TextBox)element;
                box.TextChanging -= ApplyInput;
                box.TextCompositionStarted -= StartReading;
                box.TextCompositionChanged -= TrackReading;
                box.TextCompositionEnded -= CompleteReading;
                box.LostFocus -= InputLostFocus;
                box.Unloaded -= InputUnloaded;
                EditingComposition.End(box);
                box.Tag = null;
                box.Text = "";
            });

    private static void InputLostFocus(object sender, RoutedEventArgs args) => EditingComposition.Leave(sender);

    private static void InputUnloaded(object sender, RoutedEventArgs args) => EditingComposition.End(sender);

    private static void StartReading(Native.TextBox box, Native.TextCompositionStartedEventArgs args)
    {
        EditingComposition.Start(box);
        (box.Tag as InputHandler)?.Ime?.Start();
    }

    private static void TrackReading(Native.TextBox box, Native.TextCompositionChangedEventArgs args) =>
        (box.Tag as InputHandler)?.Ime?.Observe(box.Text, args.StartIndex, args.Length);

    private static void CompleteReading(Native.TextBox box, Native.TextCompositionEndedEventArgs args)
    {
        if (box.Tag is InputHandler { Ime: { } ime, Suggest: { } suggest })
        {
            var (value, start, length) = (box.Text, args.StartIndex, args.Length);
            suggest(current => ime.Finish(value, start, length, current) ?? current);
        }
        EditingComposition.End(box);
    }

    private static void ApplyInput(Native.TextBox box, Native.TextBoxTextChangingEventArgs args)
    {
        if (box.Tag is InputHandler handler) handler.Change(box.Text);
    }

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

    public static Element Pair(Element first, Element second) => Grid(
        [GridSize.Star(), GridSize.Px(8), GridSize.Star()], [GridSize.Auto], first, second.Grid(column: 2));

    public static FlexElement Toolbar(params Element?[] items) =>
        FlexRow(items) with { ColumnGap = 8, RowGap = 8, AlignItems = FlexAlign.FlexEnd, Wrap = FlexWrap.Wrap };

    public static Element Switcher(string id, string[] labels, int selected, Action<int> change) =>
        HStack(4, labels.Select((label, i) => Btn(id + i, label, () => { if (i != selected) change(i); }, primary: i == selected)
            .AutomationName(i == selected ? label + "（選択中）" : label).WithKey(id + i)).ToArray());

    public static ScrollViewerElement FormScroll(Element body) => ScrollViewer(body) with
    {
        HorizontalScrollMode = Native.ScrollMode.Disabled,
        HorizontalScrollBarVisibility = Native.ScrollBarVisibility.Disabled
    };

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
            return TextInput(text, setText, placeholder: Props.Placeholder).Width(208).AutomationId(Props.Id)
                .AutomationName(Props.Placeholder).ToolTip("Ctrl+F");
        }
    }

    public static string ErrorMessage(Exception error) => error switch
    {
        UseCaseException known => known.Message,
        ZenValidation.ValidationException { Result.Count: > 0 } invalid => invalid.Result[0].Message,
        OperationCanceledException => "操作を取り消しました。",
        _ => "処理が完了しませんでした。入力を確認して再度お試しください。"
    };
}
