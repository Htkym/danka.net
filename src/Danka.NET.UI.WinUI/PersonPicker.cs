using Danka.NET.Application.Ledger;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Native = Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

internal static partial class DankaUI
{
    internal sealed record PersonChoice(PersonListRow? Person, string NewName = "");

    public static async ValueTask<PersonChoice?> PickPersonAsync(WorkspaceInteraction interaction, string title,
        PersonRoster roster, CancellationToken ct)
    {
        var dialog = interaction.Dialog(title, "");
        dialog.Resources["ContentDialogMaxWidth"] = 980d;
        dialog.CloseButtonText = "キャンセル";
        PersonChoice? choice = null;
        void Select(PersonChoice value)
        {
            if (choice is not null || ct.IsCancellationRequested || EditingComposition.IsComposing) return;
            choice = value;
            dialog.Hide();
        }
        using var host = new ReactorHostControl
        {
            ComponentFactory = () => new PersonPicker(roster, Select),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        var root = dialog.XamlRoot;
        void Fit()
        {
            host.Width = Math.Clamp(root.Size.Width - 128, 280, 920);
            host.Height = Math.Clamp(root.Size.Height - 212, 224, 570);
        }
        void Resize(XamlRoot sender, XamlRootChangedEventArgs args) => Fit();
        Fit();
        dialog.Content = host;
        root.Changed += Resize;
        try { return await WorkspaceInteraction.ShowAsync(dialog, _ => choice, ct); }
        finally { root.Changed -= Resize; }
    }

    private sealed class PersonPicker(PersonRoster roster, Action<PersonChoice> select) : Component
    {
        private Native.Button? first;

        private void FromSearch(object sender, KeyRoutedEventArgs args)
        {
            if (args.Key == VirtualKey.Down && !EditingComposition.IsComposing && first is { IsLoaded: true })
                args.Handled = first.Focus(FocusState.Keyboard);
        }

        public override Element Render()
        {
            var (text, setText) = UseState("");
            var (registered, setRegistered) = UseState(false);
            var (page, setPage) = UseState(0);
            var matches = roster.Filter(text);
            var subject = roster.Purpose == PersonPurpose.Subject;
            var rows = subject ? matches.Where(row => row.IsDeceased == registered).ToArray() : matches;
            var saved = registered ? rows.Length : matches.Length - rows.Length;
            const int size = 40;
            var pages = Math.Max(1, (rows.Length + size - 1) / size);
            var currentPage = Math.Clamp(page, 0, pages - 1);
            var visible = rows.Skip(currentPage * size).Take(size).ToArray();
            var buttons = new Native.Button?[visible.Length];
            Native.TextBox? field = null;
            void SearchFor(string value) { setText(value); setPage(0); }
            void ShowRegistered(bool value) { setRegistered(value); setPage(0); }
            var search = TextInput(text, SearchFor, placeholder: "氏名・読み・旧姓・世帯・生年月日・戒名", capture: box => field = box)
                .AutomationId("DeathPersonSearch").AutomationName("名簿を検索");
            Element Entry(PersonListRow row, int index) => Row(row, registered)
                .Set(button =>
                {
                    buttons[index] = button;
                    if (index == 0) first = button;
                })
                .OnKeyDown((_, args) =>
                {
                    if (args.Key is not (VirtualKey.Up or VirtualKey.Down)) return;
                    var target = index + (args.Key == VirtualKey.Up ? -1 : 1);
                    if (target < 0) field?.Focus(FocusState.Keyboard);
                    else if (target < buttons.Length) buttons[target]?.Focus(FocusState.Keyboard);
                    args.Handled = true;
                });
            var filters = subject
                ? Switcher("DeathPersonFilter", [$"未登録 {matches.Length - saved:N0}人", $"過去帳に登録済み {saved:N0}人"],
                    registered ? 1 : 0, i => ShowRegistered(i == 1))
                : Label($"{rows.Length:N0}人").Foreground(Theme.SecondaryText).VAlign(VerticalAlignment.Center);
            var header = Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                search, filters.Margin(left: 12).Grid(column: 1))
                .OnMount(element => element.PreviewKeyDown += FromSearch)
                .OnUnmount(element => element.PreviewKeyDown -= FromSearch);
            var body = rows.Length == 0
                ? subject && matches.Length > 0
                    ? Empty(registered ? "登録済みの方はいません" : "該当する方は過去帳に登録済みです",
                        Btn("DeathPersonOther", registered ? "未登録の方を表示" : "登録済みの方を表示", () => ShowRegistered(!registered)))
                    : Empty(text.Length == 0 ? "選べる方がいません" : "該当する方がいません",
                        text.Length > 0 ? Btn("DeathPersonReset", "検索をクリア", () => SearchFor("")) : null)
                : FormScroll(VStack(2, visible.Select((row, index) => Entry(row, index).WithKey(row.Id.ToString("N"))).ToArray())
                    .Margin(right: 12)).WithKey($"{registered}-{currentPage}-{text}");
            var footer = Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                registered || roster.Purpose == PersonPurpose.Successor ? null :
                    Btn("DeathPersonCreate", "名簿にいない方を入力", () => select(new(null, text.Trim()))).HAlign(HorizontalAlignment.Left),
                pages <= 1 ? null : HStack(8,
                    Btn("DeathPersonPrevious", "前へ", () => setPage(currentPage - 1), currentPage > 0),
                    Label($"{currentPage + 1} / {pages}").VAlign(VerticalAlignment.Center),
                    Btn("DeathPersonNext", "次へ", () => setPage(currentPage + 1), currentPage + 1 < pages)).Grid(column: 1));
            return Grid([GridSize.Star()], [GridSize.Auto, GridSize.Auto, GridSize.Star(), GridSize.Auto],
                header, Columns(Label("氏名・読み", 13, true), Label("世帯", 13, true), Label("生年月日", 13, true),
                    Label("戒名・法名", 13, true), null).Foreground(Theme.SecondaryText).Margin(12, 16, 24, 6).Grid(row: 1),
                body.Grid(row: 2), footer.Margin(top: 10).Grid(row: 3));
        }

        private static Element Columns(Element name, Element homes, Element birth, Element dharma, Element? action) =>
            Grid([GridSize.Star(5), GridSize.Star(5), GridSize.Star(4), GridSize.Star(4), GridSize.Px(68)], [GridSize.Auto],
                name, homes.Grid(column: 1), birth.Grid(column: 2), dharma.Grid(column: 3), action?.Grid(column: 4));

        private ButtonElement Row(PersonListRow person, bool registered)
        {
            var action = registered ? "開く" : "選ぶ";
            var key = person.Id.ToString("N");
            static Element Value(string? value, string? reading = null, bool bold = false) =>
                VStack(2, Label(string.IsNullOrWhiteSpace(value) ? "—" : value, bold ? 15 : 14, bold),
                    reading is { Length: > 0 } ? Label(reading, 12).Foreground(Theme.SecondaryText) : null)
                    .VAlign(VerticalAlignment.Center).Margin(right: 8);
            var content = Columns(Value(person.NameRaw, person.ReadingRaw, true), Value(person.Households),
                Value(person.BirthDateRaw), Value(person.DharmaNameRaw, person.DharmaReadingRaw),
                Label(action + "  ›", 14, true).Foreground(Theme.AccentText).VAlign(VerticalAlignment.Center).HAlign(HorizontalAlignment.Right));
            return Button(content, () => select(new(person))).Padding(11, 7)
                .HAlign(HorizontalAlignment.Stretch).HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .AutomationId("DeathPerson-" + key)
                .AutomationName($"{person.NameRaw}　{person.ReadingRaw}　{person.Households}　{person.BirthDateRaw}　{person.DharmaNameRaw}　{person.DharmaReadingRaw}　{action}");
        }
    }
}
