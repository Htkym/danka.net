using Danka.NET.Application.Genealogy;
using Danka.NET.Domain.Genealogy;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml;
using Windows.System;
using Native = Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Advanced.Factories;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private double treeWidth, treeHeight;
    private double? treeZoom;
    private readonly Dictionary<Guid, Native.Button> treeButtons = [];

    private double TreeScale => treeZoom ?? Math.Clamp(Math.Min((treeWidth - 36) / Math.Max(1, layout.Width),
        (treeHeight - 36) / Math.Max(1, layout.Height)), 0.05, 1);

    private Element FamilyTreeCanvas()
    {
        if (layout.Cards.Count == 0) return Empty("この世帯に家族や過去帳の故人を登録すると、ここに表示されます。");
        var drawing = layout;
        var scale = TreeScale;
        var width = drawing.Width * scale;
        var height = drawing.Height * scale;
        var color = new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Foreground);
        var layers = new List<Element>();
        const int tile = 1536;
        for (var left = 0; left < width; left += tile)
        for (var top = 0; top < height; top += tile)
        {
            var x = left;
            var y = top;
            layers.Add(Place(Win2DCanvas((session, _) =>
            {
                using var dashed = new CanvasStrokeStyle { DashStyle = CanvasDashStyle.Dash };
                foreach (var line in drawing.Segments)
                {
                    var a = new System.Numerics.Vector2((float)(line.X1 * scale - x), (float)(line.Y1 * scale - y));
                    var b = new System.Numerics.Vector2((float)(line.X2 * scale - x), (float)(line.Y2 * scale - y));
                    session.DrawLine(a, b, color, (float)Math.Max(1, 1.5 * scale), line.Dashed ? dashed : null);
                }
            }, (drawing, scale, color)).Width(Math.Min(tile, width - x)).Height(Math.Min(tile, height - y))
                .AutomationId($"FamilyLines_{x}_{y}").WithKey($"lines-{x}-{y}"), x, y));
        }
        if (drawing.UnlinkedHeadingY is { } heading)
            layers.Add(Place(Label(FamilyCardText.Unlinked, 15 * scale, true).Foreground(Theme.SecondaryText), 0, heading * scale));
        foreach (var label in drawing.Labels)
            layers.Add(Place(Label(label.Text, 14 * scale, true), (label.X - 14) * scale, (label.Y - 10) * scale));
        foreach (var card in drawing.Cards.Values.OrderBy(card => card.Y).ThenBy(card => card.X))
            layers.Add(Place(PersonCard(card.Member, scale), card.X * scale, card.Y * scale));

        var surface = Grid([GridSize.Star()], [GridSize.Star()], layers.ToArray())
            .Width(width).Height(height).Margin(12);
        return ScrollViewer(surface).AutomationId("FamilyTreeCanvas").AutomationName("家系図")
            .OnSizeChanged((_, e) =>
            {
                treeWidth = e.NewSize.Width;
                treeHeight = e.NewSize.Height;
                if (treeZoom is null && tree is not null) Changed();
            }) with
        {
            HorizontalScrollMode = Native.ScrollMode.Enabled,
            HorizontalScrollBarVisibility = Native.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Native.ScrollBarVisibility.Auto
        };

        static Element Place(Element child, double left, double top) =>
            child.HAlign(HorizontalAlignment.Left).VAlign(VerticalAlignment.Top).Margin(left, top, 0, 0);
    }

    private Element PersonCard(FamilyMember person, double scale)
    {
        var selected = person.Id == treeSelection;
        var caption = FamilyCardText.Caption(person);
        var dates = FamilyCardText.Dates(person);
        var name = NamePairText.Format(person.NameRaw, person.DharmaNameRaw);
        var text = $"{caption}　{name}　{dates}".Trim();
        var accent = person.DeathDate is not null ? Theme.SystemCaution : Theme.AccentText;

        TextBlockElement Line(string? value, double size, bool bold = false) =>
            Label(value ?? "", size * scale, bold).MaxLines(1).TextTrimming(TextTrimming.CharacterEllipsis);
        Element Column(string? value, string? reading) =>
            VStack(0, Line(value, 16, true), Line(reading, 14).Foreground(Theme.SecondaryText));
        var content = VStack(0, Line(caption, 14, true).Foreground(accent),
            Grid([GridSize.Star(), GridSize.Px(6 * scale), GridSize.Star()], [GridSize.Auto],
                Column(person.NameRaw, person.ReadingRaw), Column(person.DharmaNameRaw, person.DharmaReadingRaw).Grid(column: 2)),
            Line(dates, 14).Foreground(Theme.SecondaryText));
        return Button(content, () => ChooseCard(person.Id))
            .Width(FamilyTreeLayout.CardWidth * scale).Height(FamilyTreeLayout.CardHeight * scale)
            .Padding(7 * scale, 0).HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .Background(selected ? Theme.SubtleFill : Theme.CardBackground)
            .BorderBrush(selected ? Theme.AccentText : person.DeathDate is not null ? Theme.SystemCaution : Theme.DividerStroke)
            .BorderThickness(selected ? 2 : 1)
            .AutomationId($"FamilyMember_{person.Id:N}").AutomationName(selected ? text + "（選択中）" : text)
            .ToolTip(text).WithKey($"member-{person.Id:N}")
            .Set(button => treeButtons[person.Id] = button)
            .OnKeyDown((_, e) =>
            {
                if (e.Key is not (VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right)) return;
                var current = layout.Cards[person.Id];
                var horizontal = e.Key is VirtualKey.Left or VirtualKey.Right;
                var direction = e.Key is VirtualKey.Left or VirtualKey.Up ? -1 : 1;
                var target = layout.Cards.Values
                    .Where(card => horizontal ? card.Y == current.Y && direction * (card.X - current.X) > 0 : direction * (card.Y - current.Y) > 0)
                    .OrderBy(card => Math.Abs(card.Y - current.Y)).ThenBy(card => Math.Abs(card.X - current.X)).FirstOrDefault();
                if (target is null || !treeButtons.TryGetValue(target.Member.Id, out var button)) return;
                e.Handled = true;
                button.Focus(FocusState.Keyboard);
                ChooseCard(target.Member.Id);
            });
    }
}
