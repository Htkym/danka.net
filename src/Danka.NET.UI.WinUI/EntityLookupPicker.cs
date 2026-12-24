using Danka.NET.Application.Burial;
using Danka.NET.Application.Ledger;

namespace Danka.NET.UI.WinUI;

internal static partial class DankaUI
{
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
}

internal enum LookupKindTarget { Person, Household, Deceased, Space }
internal sealed record LookupHit(Guid Id, string Name, string Detail);
