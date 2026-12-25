using Danka.NET.Application.Burial;
using Danka.NET.Application.Ledger;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Native = Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

internal static partial class DankaUI
{
    public static Element EntityLookupPicker(string id, string label, LookupKindTarget target, Action<LookupHit> selected,
        Action<string>? createPerson = null) =>
        Component<LookupBox, LookupProps>(new(id, label, target, selected, createPerson)).WithKey(id);

    private sealed record LookupProps(string Id, string Label, LookupKindTarget Target, Action<LookupHit> Selected, Action<string>? Create);

    private sealed class LookupBox : Component<LookupProps>
    {
        private sealed record Matches(string Query, LookupKindTarget Target, LookupHit[] Hits);
        private const string Create = "＋ 新しい人物として登録して紐付ける";
        public override Element Render()
        {
            var runtime = UseContext(WorkspaceRuntime.Context);
            var lease = UseContext(WorkspaceRuntime.Lease);
            var (text, setText) = UseState("");
            var (matches, setMatches) = UseState<Matches?>(null);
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
                    var add = new Native.ListViewItem { Content = Create };
                    AutomationProperties.SetAutomationId(add, Props.Id + "-Create");
                    AutomationProperties.SetName(add, Create);
                    suggestions.Add(add);
                }
                return suggestions.ToArray();
            }, current, canCreate);
            var picker = AutoSuggestBox(text, setText).Header(Props.Label).AutomationName(Props.Label)
                .AutomationId(Props.Id).OnMount(element =>
                {
                    var box = (Native.AutoSuggestBox)element;
                    box.UpdateTextOnSelect = false;
                    box.QuerySubmitted += (_, args) =>
                    {
                        if (args.ChosenSuggestion is not Native.ListViewItem item || lease.CancellationToken.IsCancellationRequested ||
                            box.ItemsSource is not Native.ListViewItem[] visible || !visible.Contains(item)) return;
                        if (item.Tag is LookupHit hit) Props.Selected(hit);
                        else Props.Create?.Invoke(box.Text);
                        setText("");
                    };
                }).Set(box =>
                {
                    if (ReferenceEquals(box.ItemsSource, items)) return;
                    box.ItemsSource = items;
                    box.IsSuggestionListOpen = items.Length > 0;
                });
            return VStack(4, picker, message.Length > 0 ? Label(message, 12) : null);
        }

        private static Native.ListViewItem Suggestion(string id, LookupHit hit)
        {
            var name = new Native.TextBlock { Text = hit.Name, TextTrimming = TextTrimming.CharacterEllipsis };
            var detail = new Native.TextBlock { Text = hit.Detail, TextTrimming = TextTrimming.CharacterEllipsis };
            Native.Grid.SetColumn(detail, 1);
            var row = new Native.Grid
            {
                ColumnSpacing = 12,
                ColumnDefinitions =
                {
                    new Native.ColumnDefinition { Width = new GridLength(144) },
                    new Native.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                },
                Children = { name, detail }
            };
            var item = new Native.ListViewItem { Content = row, Tag = hit, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(item, $"{id}-{hit.Id:N}");
            AutomationProperties.SetName(item, $"{hit.Name}　{hit.Detail}");
            Native.ToolTipService.SetToolTip(item, $"{hit.Name}　{hit.Detail}");
            return item;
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
}

internal enum LookupKindTarget { Person, Household, Deceased, Space }
internal sealed record LookupHit(Guid Id, string Name, string Detail);
