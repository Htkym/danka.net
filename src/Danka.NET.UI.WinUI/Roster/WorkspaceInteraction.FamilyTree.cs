using Danka.NET.Application.Common;
using Danka.NET.Application.Genealogy;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class WorkspaceInteraction
{
    private static TextBox TreeField(string id, string title, int limit, string? value = null)
    {
        var box = new TextBox { Header = title, MaxLength = limit, Text = value ?? "" };
        AutomationProperties.SetAutomationId(box, id);
        AutomationProperties.SetName(box, title);
        return box;
    }

    internal async ValueTask<NewRelative?> NewRelativeAsync(Guid householdId, string relation, bool deceased, Guid actor, CancellationToken ct)
    {
        var dialog = Dialog($"{relation}を追加してつなぐ", "");
        var name = TreeField("RelativeName", deceased ? "俗名（必須）" : "氏名（必須）", 512);
        var reading = TreeField("RelativeReading", "読み", 512);
        var dharma = TreeField("RelativeDharma", deceased ? "戒名・法名" : "生前戒名・法名", 4096);
        var phonetic = TreeField("RelativeDharmaReading", "戒名・法名の読み", 4096);
        var death = TreeField("RelativeDeath", "没年月日（不明なら「不詳」）", 2048);
        var role = TreeField("RelativeRole", "世帯の代表者から見た続柄", 128);
        var alert = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var fields = new Grid { ColumnSpacing = 12 };
        fields.ColumnDefinitions.Add(new());
        fields.ColumnDefinitions.Add(new());
        fields.Children.Add(new StackPanel { Spacing = 8, Children = { name, reading } });
        var right = new StackPanel { Spacing = 8, Children = { dharma, phonetic } };
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(right, 1);
        fields.Children.Add(right);
        var body = new StackPanel { Spacing = 8, Children = { fields, role } };
        if (deceased) body.Children.Add(death);
        body.Children.Add(alert);
        dialog.Content = body;
        dialog.CloseButtonText = "キャンセル";
        dialog.PrimaryButtonText = "追加してつなぐ";
        NewRelative? result = null;
        dialog.PrimaryButtonClick += (_, e) =>
        {
            try
            {
                if (Blank(name)) throw Missing("名前を入力してください。");
                if (Blank(dharma) && !Blank(phonetic)) throw Missing("戒名・法名を入力してください。");
                if (deceased && Blank(death)) throw Missing("没年月日がわからない場合は「不詳」と入力してください。");
                result = new(Guid.NewGuid(), householdId, name.Text, Optional(reading), Optional(dharma), Optional(phonetic),
                    deceased ? DateInput.Parse(death.Text).ToDate(actor) : null, Optional(role));
            }
            catch (UseCaseException error)
            {
                alert.Text = error.Message;
                e.Cancel = true;
            }
        };
        return await ShowAsync(dialog, answer => answer == ContentDialogResult.Primary ? result : null, ct);

        static UseCaseException Missing(string message) => new("VALIDATION_FAILED", message);
        static bool Blank(TextBox box) => string.IsNullOrWhiteSpace(box.Text);
        static string? Optional(TextBox box) => Blank(box) ? null : box.Text;
    }

    internal async ValueTask<(KinshipLinkInput Input, string Reason)?> EditKinshipAsync(string name, KinshipLinkInput input, string? labelFor, CancellationToken ct)
    {
        var dialog = Dialog("つながりを訂正", "");
        var spouse = input.Kind == KinshipKind.Spouse;
        var special = new CheckBox { Content = spouse ? "前配偶者" : "養子縁組", IsChecked = input.LineageKind != LineageKind.Standard };
        AutomationProperties.SetAutomationId(special, "EditTreeLineage");
        var label = TreeField("EditTreeLabel", labelFor is null ? "続柄の表記" : $"{labelFor}の枠に添える続柄", 128, input.RelationLabelRaw);
        var note = TreeField("EditTreeNote", "備考（寺務用）", 4096, input.NoteRaw);
        var reason = TreeField("EditTreeReason", "変更理由（必須）", 2048);
        dialog.Content = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap },
            special, label, note, reason } };
        if (!await ConfirmKinshipAsync(dialog, reason, "訂正する", ct)) return null;
        var lineage = special.IsChecked != true ? LineageKind.Standard : spouse ? LineageKind.FormerSpouse : LineageKind.Adopted;
        return (input with { LineageKind = lineage, RelationLabelRaw = label.Text.Length == 0 ? null : label.Text,
            NoteRaw = note.Text.Length == 0 ? null : note.Text }, reason.Text);
    }

    internal async ValueTask<string?> RemoveKinshipAsync(string name, CancellationToken ct)
    {
        var dialog = Dialog("家系図のつながりを解除しますか。", "");
        var reason = TreeField("RemoveTreeReason", "解除理由（必須）", 2048);
        dialog.Content = new StackPanel { Spacing = 12, Children =
            { new TextBlock { Text = $"{name}との線を外します。名簿と過去帳の記録は残ります。", TextWrapping = TextWrapping.Wrap }, reason } };
        return await ConfirmKinshipAsync(dialog, reason, "解除する", ct) ? reason.Text : null;
    }

    private static ValueTask<bool> ConfirmKinshipAsync(ContentDialog dialog, TextBox reason, string action, CancellationToken ct)
    {
        dialog.PrimaryButtonText = action;
        dialog.IsPrimaryButtonEnabled = false;
        reason.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(reason.Text);
        dialog.CloseButtonText = "キャンセル";
        return ShowAsync(dialog, answer => answer == ContentDialogResult.Primary, ct);
    }
}
