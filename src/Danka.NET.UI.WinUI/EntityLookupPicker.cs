using Danka.NET.Application.Burial;
using Danka.NET.Application.Ledger;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Native = Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

internal static partial class DankaUI
{
    public static Element EntityLookupPicker(string id, string label, LookupKindTarget target, Action<LookupHit> selected,
        Action<string>? createPerson = null, Func<Guid, bool>? includes = null) =>
        Component<LookupBox, LookupProps>(new(id, label, target, selected, createPerson, includes)).WithKey(id);

    private sealed record LookupProps(string Id, string Label, LookupKindTarget Target, Action<LookupHit> Selected,
        Action<string>? Create, Func<Guid, bool>? Includes);

    private sealed class LookupBox : Component<LookupProps>
    {
        private sealed record Matches(string Query, LookupKindTarget Target, LookupHit[] Hits);
        private const string Create = "＋ 新しい人物として登録して紐付ける";
        private Action<Native.AutoSuggestBox, Native.AutoSuggestBoxQuerySubmittedEventArgs>? submit;

        private void Submit(Native.AutoSuggestBox sender, Native.AutoSuggestBoxQuerySubmittedEventArgs e) => submit?.Invoke(sender, e);

        public override Element Render()
        {
            var runtime = UseContext(WorkspaceRuntime.Context);
            var lease = UseContext(WorkspaceRuntime.Lease);
            var (text, setText) = UseState("");
            var (matches, setMatches) = UseState<Matches?>(null);
            var (picked, setPicked) = UseState<LookupHit?>(null);
            var (message, setMessage) = UseState("");
            UseEffect(() =>
            {
                var pending = new CancellationTokenSource();
                var ct = pending.Token;
                var target = Props.Target;
                async Task SearchAsync()
                {
                    setMatches(null);
                    setMessage("");
                    if (string.IsNullOrWhiteSpace(text)) return;
                    try
                    {
                        var guard = new SessionGuard(runtime.Session, lease, ct);
                        await Task.Delay(150, ct);
                        var result = await guard.SendAsync(Permission.Read, token => FindAsync(runtime.Bus, target, text, token), ct);
                        ct.ThrowIfCancellationRequested();
                        setMatches(new(text, target, result));
                        if (result.Length == 0) setMessage("該当する記録がありません");
                    }
                    catch (Exception error) { if (!ct.IsCancellationRequested) setMessage(ErrorMessage(error)); }
                }
                _ = SearchAsync();
                return () => { pending.Cancel(); pending.Dispose(); };
            }, text, Props.Target);
            var current = matches?.Query == text && matches?.Target == Props.Target ? matches : null;
            var canCreate = Props.Create is not null && current is not null;
            var items = UseMemo(() =>
            {
                var suggestions = (current?.Hits ?? []).Select(hit => Suggestion(Props.Id, hit)).ToList();
                if (canCreate)
                {
                    var add = new Native.ListViewItem { Content = new Native.TextBlock { Text = Create } };
                    AutomationProperties.SetAutomationId(add, Props.Id + "-Create");
                    AutomationProperties.SetName(add, Create);
                    suggestions.Add(add);
                }
                return suggestions.ToArray();
            }, current, canCreate);
            var global = Props.Target == LookupKindTarget.All;
            submit = (box, args) =>
            {
                if (lease.CancellationToken.IsCancellationRequested || current is null || current.Query != box.Text ||
                    box.ItemsSource is not Native.ListViewItem[] visible || !ReferenceEquals(visible, items)) return;
                var chosen = args.ChosenSuggestion;
                var item = visible.FirstOrDefault(row => ReferenceEquals(row, chosen) || ReferenceEquals(row.Content, chosen));
                if (chosen is null && global && visible.Length == 1) item = visible[0];
                if (item is null) return;
                if (item.Tag is LookupHit hit)
                {
                    if (Props.Includes is not null) setPicked(hit);
                    if (Props.Includes?.Invoke(hit.Id) != true) Props.Selected(hit);
                }
                else Props.Create?.Invoke(box.Text);
                setText("");
            };
            var picker = AutoSuggestBox(text, setText).AutomationName(Props.Label)
                .AutomationId(Props.Id).OnMount(element =>
                {
                    var box = (Native.AutoSuggestBox)element;
                    box.UpdateTextOnSelect = false;
                    box.GotFocus += FocusLookup;
                    box.QuerySubmitted += Submit;
                }).OnUnmount(element =>
                {
                    var box = (Native.AutoSuggestBox)element;
                    box.QuerySubmitted -= Submit;
                    box.GotFocus -= FocusLookup;
                    box.IsSuggestionListOpen = false;
                    box.ItemsSource = null;
                    submit = null;
                }).Set(box =>
                {
                    box.Header = global ? null : Props.Label;
                    box.PlaceholderText = global ? "横断検索　Ctrl+K" : "";
                    box.MaxSuggestionListHeight = 420;
                }).Set(box =>
                {
                    if (ReferenceEquals(box.ItemsSource, items)) return;
                    box.ItemsSource = items;
                    box.IsSuggestionListOpen = items.Length > 0;
                });
            if (global)
                return picker.ToolTip(message.Length > 0 ? message : "世帯・氏名・旧姓・電話番号・戒名（法名）・区画番号で検索");
            return VStack(4, picker, message.Length > 0 ? Label(message, 12) :
                text.Length == 0 && picked is not null && Props.Includes?.Invoke(picked.Id) == true
                    ? SelectedValue(Props.Id, "追加済み", picked.DisplayName) : null);
        }

        private void FocusLookup(object sender, RoutedEventArgs args)
        {
            if (args.OriginalSource is Native.TextBox)
                JapaneseInput.SetOpen(Props.Target is not (LookupKindTarget.Space or LookupKindTarget.Interment));
        }

        private static Native.ListViewItem Suggestion(string id, LookupHit hit)
        {
            var title = hit.Kind is null ? hit.Name : $"{hit.Kind}　{hit.Name}";
            var name = Column(title, hit.Reading);
            var dharma = Column(hit.DharmaName ?? "", hit.DharmaReading);
            var detail = Column(hit.Detail, null);
            Native.Grid.SetColumn(dharma, 1);
            Native.Grid.SetColumn(detail, 2);
            var row = new Native.Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions =
                {
                    new Native.ColumnDefinition { Width = new GridLength(10, GridUnitType.Star), MaxWidth = 200 },
                    new Native.ColumnDefinition { Width = new GridLength(hit.DharmaName is null ? 0 : 9, GridUnitType.Star), MaxWidth = 180 },
                    new Native.ColumnDefinition { Width = new GridLength(7, GridUnitType.Star) }
                },
                Children = { name, dharma, detail }
            };
            var text = string.Join("　", new[] { title, hit.DharmaName, hit.Reading, hit.DharmaReading, hit.Detail }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            var item = new Native.ListViewItem { Content = row, Tag = hit, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(item, $"{id}-{hit.Id:N}");
            AutomationProperties.SetName(item, text);
            Native.ToolTipService.SetToolTip(item, text);
            return item;

            static Native.TextBlock Column(string value, string? reading) => new()
            {
                Text = string.IsNullOrWhiteSpace(reading) ? value : $"{value}\n{reading}",
                FontSize = 14, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis
            };
        }
    }

    private static async ValueTask<LookupHit[]> FindAsync(IZendiator bus, LookupKindTarget target, string text, CancellationToken token)
    {
        static LookupHit Person(PersonListRow row) => new(row.Id, row.NameRaw, row.Households, Area.Roster,
            "人物", row.DharmaNameRaw, row.ReadingRaw, row.DharmaReadingRaw);
        static LookupHit Deceased(DeceasedListRow row) => new(row.Id, row.SecularNameRaw,
            row.DeathDateRaw ?? (row.DeathYear is { } year ? $"{year}年" : ""), Area.Memorial,
            "過去帳", row.DharmaNameRaw, row.SecularReadingRaw, row.DharmaReadingRaw);

        switch (target)
        {
            case LookupKindTarget.All:
                var matches = await bus.SendAsync(new SearchDirectory(text), token);
                return [
                    .. matches.Households.Select(h => new LookupHit(h.Id, "世帯　" + h.DisplayNameRaw, $"{h.HouseholdCode}　{h.AddressRaw}", Area.Roster)),
                    .. matches.People.Select(Person),
                    .. matches.Deceased.Select(Deceased),
                    .. matches.Spaces.Select(b => new LookupHit(b.Id, "墓所　" + b.Input.CodeRaw, b.CurrentHolders, Area.Burial))
                ];
            case LookupKindTarget.Relative:
                var deaths = await bus.SendAsync(new GetDeceasedList(text, Take: 12), token);
                var relatives = await bus.SendAsync(new GetPersonList(text, Take: 12), token);
                return deaths.Select(row => Deceased(row) with { Id = row.PersonId })
                    .Concat(relatives.Select(Person)).DistinctBy(hit => hit.Id).ToArray();
            case LookupKindTarget.Person:
                var people = await bus.SendAsync(new GetPersonList(text, Take: 12), token);
                return people.Select(Person).ToArray();
            case LookupKindTarget.Household:
                return (await bus.SendAsync(new GetHouseholdList(text, Take: 12), token))
                    .Select(h => new LookupHit(h.Id, h.DisplayNameRaw, $"{h.RepresentativeReading}　{h.AddressRaw}")).ToArray();
            case LookupKindTarget.Deceased:
                return (await bus.SendAsync(new GetDeceasedList(text, Take: 12), token))
                    .Select(Deceased).ToArray();
            default:
                return (await bus.SendAsync(new GetBurialSpaceList(Search: text, Take: 12, IntermentOnly: target == LookupKindTarget.Interment), token))
                    .Select(b => new LookupHit(b.Id, b.Input.CodeRaw, DisplayText.Of(b.Input.Kind))).ToArray();
        }
    }
}

internal enum LookupKindTarget { Person, Household, Deceased, Space, Interment, Relative, All }
internal sealed record LookupHit(Guid Id, string Name, string Detail, Area Target = Area.Roster,
    string? Kind = null, string? DharmaName = null, string? Reading = null, string? DharmaReading = null)
{
    public string DisplayName => NamePairText.Format(Name, DharmaName);
}
