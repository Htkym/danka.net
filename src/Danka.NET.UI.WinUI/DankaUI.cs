using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Burial;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Windows.System;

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
        return primary ? button.AccentButton() : button;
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
        HStack(4, labels.Select((label, i) => ToggleButton(label, i == selected, _ => { if (i != selected) change(i); })
            .AutomationId(id + i).AutomationName(label).WithKey(id + i)).ToArray());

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

    public static Element EntityLookupPicker(string id, string label, LookupKindTarget target, Action<LookupHit> selected,
        Action<string>? createPerson = null) =>
        Component<LookupBox, LookupProps>(new(id, label, target, selected, createPerson)).WithKey(id);

    private sealed record LookupProps(string Id, string Label, LookupKindTarget Target, Action<LookupHit> Selected, Action<string>? Create);

    private sealed class LookupBox : Component<LookupProps>
    {
        private const string Create = "＋ 新しい人物として登録して紐付ける";
        public override Element Render()
        {
            var runtime = UseContext(WorkspaceRuntime.Context);
            var (text, setText) = UseState("");
            var (hits, setHits) = UseState(Array.Empty<LookupHit>());
            var (message, setMessage) = UseState("");
            UseEffect(() =>
            {
                var pending = new CancellationTokenSource();
                var ct = pending.Token;
                var target = Props.Target;
                async Task SearchAsync()
                {
                    setHits([]);
                    setMessage("");
                    if (string.IsNullOrWhiteSpace(text)) return;
                    try
                    {
                        var guard = new SessionGuard(runtime.Session, runtime.Session.Capture(Permission.Read), ct);
                        ct.ThrowIfCancellationRequested();
                        var result = await guard.SendAsync(Permission.Read, token => FindAsync(runtime.Bus, target, text, token), ct);
                        setHits(result);
                        if (result.Length == 0) setMessage("該当する記録がありません");
                    }
                    catch (Exception error) { if (!ct.IsCancellationRequested) setMessage(ErrorMessage(error)); }
                }
                _ = SearchAsync();
                return () => { pending.Cancel(); pending.Dispose(); };
            }, text, Props.Target);
            var suggestions = hits.Select((x, index) => $"{index + 1}. {x.Name}　　{x.Detail}").ToList();
            if (Props.Create is not null && !string.IsNullOrWhiteSpace(text)) suggestions.Add(Create);
            void Choose(string choice)
            {
                if (choice == Create) Props.Create?.Invoke(text);
                else
                {
                    var index = suggestions.IndexOf(choice);
                    if (index < 0 || index >= hits.Length) return;
                    Props.Selected(hits[index]);
                }
                setText("");
            }
            var picker = AutoSuggestBox(text, setText, Choose).Header(Props.Label).AutomationName(Props.Label)
                .AutomationId(Props.Id) with
            {
                Suggestions = suggestions.ToArray(), IsSuggestionListOpen = suggestions.Count != 0
            };
            return VStack(4, picker, message.Length > 0 ? Label(message, 12) : null);
        }
    }

    private static async ValueTask<LookupHit[]> FindAsync(IZendiator bus, LookupKindTarget target, string text, CancellationToken token)
    {
        switch (target)
        {
            case LookupKindTarget.Person:
                var people = await bus.SendAsync(new GetPeople(text, Take: 12), token);
                var households = new Dictionary<Guid, string>();
                foreach (var id in people.SelectMany(p => p.Households).Select(h => h.HouseholdId).Distinct())
                    households[id] = (await bus.SendAsync(new GetHousehold(id), token))?.Input.DisplayNameRaw ?? "";
                return people.Select(p => new LookupHit(p.Id, p.Input.NameRaw, $"{p.Input.ReadingRaw}　{string.Join("・", p.Households.Select(h => households[h.HouseholdId]))}")).ToArray();
            case LookupKindTarget.Household:
                return (await bus.SendAsync(new GetHouseholds(text, Take: 12), token))
                    .Select(h => new LookupHit(h.Id, h.Input.DisplayNameRaw, $"{h.Input.ReadingRaw}　{h.Input.AddressRaw}")).ToArray();
            case LookupKindTarget.Deceased:
                return (await bus.SendAsync(new GetDeceasedRecords(text, Take: 12), token))
                    .Select(d => new LookupHit(d.Id, d.Input.SecularNameRaw, $"{d.Input.DharmaNameRaw}　{d.Input.DeathDate.RawText}")).ToArray();
            default:
                return (await bus.SendAsync(new GetBurialSpaces(Search: text, Take: 12), token))
                    .Select(b => new LookupHit(b.Id, b.Input.CodeRaw, DisplayText.Of(b.Input.Kind))).ToArray();
        }
    }

    public static string ErrorMessage(Exception error) => error switch
    {
        UseCaseException known => known.Message,
        OperationCanceledException => "操作を取り消しました。",
        _ => "処理が完了しませんでした。入力を確認して再度お試しください。"
    };
}

internal enum LookupKindTarget { Person, Household, Deceased, Space }
internal sealed record LookupHit(Guid Id, string Name, string Detail);
