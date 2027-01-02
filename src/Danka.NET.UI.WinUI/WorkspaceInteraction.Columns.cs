using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Danka.NET.UI.WinUI;

public sealed partial class WorkspaceInteraction
{
    internal async ValueTask<(string[] Order, string[] Hidden)?> ChooseColumnsAsync<T>(
        string id, TableColumnDef<T>[] definitions, TableLayout saved, CancellationToken ct)
    {
        var order = TableLayoutResolver.Order(definitions, saved).ToList();
        var visible = TableLayoutResolver.Resolve(definitions, saved).Select(c => c.Key).ToHashSet();
        var dialog = Dialog("列の表示・並び順", "");
        var list = new StackPanel { Spacing = 4, MinWidth = 324 };
        var hint = new TextBlock { Text = "最低1つの列を表示してください。" };
        var reset = new Button { Content = $"既定の{definitions.Count(c => c.DefaultVisible)}列に戻す" };
        AutomationProperties.SetAutomationId(reset, id + "ColumnsReset");
        reset.Click += (_, _) =>
        {
            order = definitions.ToList();
            visible = definitions.Where(c => c.DefaultVisible).Select(c => c.Key).ToHashSet();
            Refresh();
        };
        void Refresh(string? focus = null)
        {
            list.Children.Clear();
            var choices = new Dictionary<string, CheckBox>();
            void UpdateEnabled()
            {
                hint.Visibility = visible.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
                foreach (var (key, box) in choices) box.IsEnabled = visible.Count != 1 || !visible.Contains(key);
            }
            foreach (var column in order)
            {
                var index = choices.Count;
                var check = new CheckBox { Content = column.Header, IsChecked = visible.Contains(column.Key) };
                choices.Add(column.Key, check);
                AutomationProperties.SetAutomationId(check, id + "Column_" + column.Key);
                check.Click += (_, _) =>
                {
                    if (check.IsChecked == true) visible.Add(column.Key);
                    else visible.Remove(column.Key);
                    UpdateEnabled();
                };
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new());
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.Children.Add(check);
                void MoveButton(int step, string direction, string caption)
                {
                    var destination = index + step;
                    var move = new Button { Content = caption, IsEnabled = destination >= 0 && destination < order.Count };
                    AutomationProperties.SetAutomationId(move, id + direction + column.Key);
                    AutomationProperties.SetName(move, column.Header + "を" + caption);
                    move.Click += (_, _) =>
                    {
                        (order[index], order[destination]) = (order[destination], order[index]);
                        Refresh(column.Key);
                    };
                    Microsoft.UI.Xaml.Controls.Grid.SetColumn(move, step < 0 ? 1 : 2);
                    row.Children.Add(move);
                }
                MoveButton(-1, "ColumnUp_", "↑ 上へ");
                MoveButton(1, "ColumnDown_", "↓ 下へ");
                list.Children.Add(row);
            }
            UpdateEnabled();
            if (focus is not null) choices[focus].Focus(FocusState.Programmatic);
        }
        Refresh();
        dialog.Content = new StackPanel
        {
            Spacing = 8,
            Children = { new ScrollViewer { Content = list, MaxHeight = Math.Clamp(dialog.XamlRoot.Size.Height - 260, 176, 480) }, hint, reset }
        };
        dialog.PrimaryButtonText = "適用";
        dialog.CloseButtonText = "キャンセル";
        if (!await ShowAsync(dialog, result => result == ContentDialogResult.Primary, ct)) return null;
        return (order.Select(c => c.Key).ToArray(), order.Where(c => !visible.Contains(c.Key)).Select(c => c.Key).ToArray());
    }
}
