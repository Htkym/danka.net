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
        private Action<Native.AutoSuggestBox, Native.AutoSuggestBoxQuerySubmittedEventArgs>? submit;

        private void Submit(Native.AutoSuggestBox sender, Native.AutoSuggestBoxQuerySubmittedEventArgs e) => submit?.Invoke(sender, e);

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
            var global = Props.Target == LookupKindTarget.All;
            submit = (box, args) =>
            {
                if (lease.CancellationToken.IsCancellationRequested || current is null || current.Query != box.Text ||
                    box.ItemsSource is not Native.ListViewItem[] visible || !ReferenceEquals(visible, items)) return;
                var item = args.ChosenSuggestion as Native.ListViewItem;
                if (item is null && global && visible.Length == 1) item = visible[0];
                if (item is null || !visible.Contains(item)) return;
                if (item.Tag is LookupHit hit) Props.Selected(hit);
                else Props.Create?.Invoke(box.Text);
                setText("");
            };
            var picker = AutoSuggestBox(text, setText).AutomationName(Props.Label)
                .AutomationId(Props.Id).OnMount(element =>
                {
                    var box = (Native.AutoSuggestBox)element;
                    box.UpdateTextOnSelect = false;
                    box.QuerySubmitted += Submit;
                }).OnUnmount(element =>
                {
                    var box = (Native.AutoSuggestBox)element;
                    box.QuerySubmitted -= Submit;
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
                return picker.ToolTip(message.Length > 0 ? message : "世帯・氏名・旧姓・電話番号・法名・区画番号で検索");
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
            case LookupKindTarget.All:
                var matches = await bus.SendAsync(new SearchDirectory(text), token);
                return [
                    .. matches.Households.Select(h => new LookupHit(h.Id, "世帯　" + h.DisplayNameRaw, $"{h.HouseholdCode}　{h.AddressRaw}", Area.Roster)),
                    .. matches.People.Select(p => new LookupHit(p.Id, "人物　" + p.NameRaw, $"{p.ReadingRaw}　{p.DharmaNameRaw}　{p.Households}", Area.Roster)),
                    .. matches.Deceased.Select(d => new LookupHit(d.Id, "過去帳　" + d.SecularNameRaw, $"{d.DharmaNameRaw}　{d.DeathDateRaw}", Area.Memorial)),
                    .. matches.Spaces.Select(b => new LookupHit(b.Id, "墓所　" + b.Input.CodeRaw, b.CurrentHolders, Area.Burial))
                ];
            case LookupKindTarget.Person:
                var people = await bus.SendAsync(new GetPersonList(text, Take: 12), token);
                return people.Select(p => new LookupHit(p.Id, p.NameRaw, $"{p.ReadingRaw}　{p.Households}")).ToArray();
            case LookupKindTarget.Household:
                return (await bus.SendAsync(new GetHouseholdList(text, Take: 12), token))
                    .Select(h => new LookupHit(h.Id, h.DisplayNameRaw, $"{h.ReadingRaw}　{h.AddressRaw}")).ToArray();
            case LookupKindTarget.Deceased:
                return (await bus.SendAsync(new GetDeceasedList(text, Take: 12), token))
                    .Select(d => new LookupHit(d.Id, d.SecularNameRaw, $"{d.DharmaNameRaw}　{d.DeathDateRaw}")).ToArray();
            default:
                return (await bus.SendAsync(new GetBurialSpaceList(Search: text, Take: 12), token))
                    .Select(b => new LookupHit(b.Id, b.Input.CodeRaw, DisplayText.Of(b.Input.Kind))).ToArray();
        }
    }
}

internal enum LookupKindTarget { Person, Household, Deceased, Space, All }
internal sealed record LookupHit(Guid Id, string Name, string Detail, Area Target = Area.Roster);
