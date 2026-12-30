using Danka.NET.Domain.Records;

namespace Danka.NET.Domain.Genealogy;

public sealed partial record FamilyTreeLayout
{
    private readonly record struct Source(Guid First, Guid Second, bool Adopted);

    private static double Connect(Dictionary<Guid, FamilyCard> cards, FamilyConnection[] parents, FamilyConnection[] spouses,
        List<FamilySegment> segments, List<FamilyLabel> labels, double width)
    {
        var couples = new HashSet<(Guid, Guid)>();
        var detours = new List<(FamilyCard A, FamilyCard B, bool Former)>();
        var channels = new Dictionary<int, (int Count, int Next)>();
        var occupied = new Dictionary<int, HashSet<double>>();
        foreach (var link in spouses)
        {
            var a = cards[link.FirstPersonId];
            var b = cards[link.SecondPersonId];
            if (a.Y > b.Y || a.Y == b.Y && a.X > b.X) (a, b) = (b, a);
            var former = link.LineageKind == LineageKind.FormerSpouse;
            if (a.Y != b.Y || b.X - a.X != CoupleStep)
            {
                detours.Add((a, b, former));
                AddChannel(a.Generation);
                if (b.Generation > a.Generation + 1) AddChannel(b.Generation - 1);
                continue;
            }
            couples.Add((a.Member.Id, b.Member.Id));
            var mid = a.Y + CardHeight / 2;
            if (former) Line(a.X + CardWidth, mid, b.X, mid, true);
            else
            {
                Line(a.X + CardWidth, mid - 2, b.X, mid - 2);
                Line(a.X + CardWidth, mid + 2, b.X, mid + 2);
            }
        }

        var branches = new Dictionary<Source, List<(FamilyCard Child, double X)>>();
        foreach (var childLinks in parents.GroupBy(l => l.SecondPersonId))
        {
            var child = cards[childLinks.Key];
            var sorted = childLinks.OrderBy(l => cards[l.FirstPersonId].X).ToArray();
            var sources = new List<Source>();
            for (var i = 0; i < sorted.Length; i++)
            {
                var parent = sorted[i];
                var partner = Guid.Empty;
                if (i + 1 < sorted.Length && parent.LineageKind == sorted[i + 1].LineageKind &&
                    couples.Contains((parent.FirstPersonId, sorted[i + 1].FirstPersonId)))
                    partner = sorted[++i].FirstPersonId;
                sources.Add(new(parent.FirstPersonId, partner, parent.LineageKind == LineageKind.Adopted));
            }
            for (var i = 0; i < sources.Count; i++)
            {
                if (!branches.TryGetValue(sources[i], out var list)) branches[sources[i]] = list = [];
                list.Add((child, child.X + CardWidth / 2 + (i - (sources.Count - 1) / 2d) * 40));
            }
        }

        var anchors = new Dictionary<Source, double>();
        foreach (var (source, targets) in branches)
        {
            var parent = cards[source.First];
            var x = parent.X + CardWidth / 2 + (source.Second == Guid.Empty ? 0 : CoupleStep / 2);
            if (branches.ContainsKey(source with { Adopted = !source.Adopted })) x += source.Adopted ? 5 : -5;
            anchors.Add(source, Port(parent.Generation, x, source.Adopted));
            foreach (var level in targets.Select(t => t.Child.Generation - 1).Append(parent.Generation).Distinct())
                AddChannel(level);
        }

        foreach (var (source, targets) in branches)
        {
            var parent = cards[source.First];
            var x = anchors[source];
            var start = parent.Y + (source.Second == Guid.Empty ? CardHeight : CardHeight / 2);
            var top = Channel(parent.Generation);
            Stem(x, start, top, source.Adopted);
            var left = x;
            var right = x;
            var outer = 0d;
            var previousY = top;
            foreach (var row in targets.GroupBy(t => t.Child.Generation).OrderBy(r => r.Key))
            {
                var adjacent = row.Key == parent.Generation + 1;
                var y = adjacent ? top : Channel(row.Key - 1);
                if (!adjacent)
                {
                    if (outer == 0)
                    {
                        width += 12;
                        outer = width - (source.Adopted ? 2 : 0);
                    }
                    right = outer;
                    Stem(outer, previousY, y, source.Adopted);
                    previousY = y;
                }
                var minimum = double.PositiveInfinity;
                foreach (var (child, preferred) in row)
                {
                    var target = adjacent && preferred == x ? x : Port(row.Key - 1, preferred, source.Adopted);
                    minimum = Math.Min(minimum, target);
                    if (adjacent) right = Math.Max(right, target);
                    if (source.Adopted)
                    {
                        labels.Add(new("養子", target, child.Y - 12));
                        Stem(target, y, child.Y - 22, true);
                        Stem(target, child.Y - 2, child.Y, true);
                    }
                    else Stem(target, y, child.Y, false);
                }
                if (adjacent) left = Math.Min(left, minimum);
                else Line(minimum, y, outer, y);
            }
            Line(left, top, right, top);
        }

        foreach (var (a, b, former) in detours)
        {
            var x1 = Port(a.Generation, a.X + CardWidth - 16, !former);
            var x2 = Port(Math.Max(a.Generation, b.Generation - 1), b.X + 16, !former);
            var y1 = a.Y + CardHeight;
            var y2 = a.Y == b.Y ? y1 : b.Y;
            var top = Channel(a.Generation);
            var bottom = b.Generation > a.Generation + 1 ? Channel(b.Generation - 1) : top;
            if (top != bottom) width += 12;
            for (var offset = former ? 0 : -2; offset <= 2; offset += 4)
            {
                Line(x1 + offset, y1, x1 + offset, top - offset, former);
                if (top != bottom)
                {
                    Line(x1 + offset, top - offset, width + offset - 2, top - offset, former);
                    Line(width + offset - 2, top - offset, width + offset - 2, bottom - offset, former);
                    Line(width + offset - 2, bottom - offset, x2 + offset, bottom - offset, former);
                }
                else Line(x1 + offset, top - offset, x2 + offset, top - offset, former);
                Line(x2 + offset, bottom - offset, x2 + offset, y2, former);
            }
        }
        return width;

        double Port(int generation, double center, bool doubleLine)
        {
            if (!occupied.TryGetValue(generation, out var used)) occupied[generation] = used = [];
            var offset = doubleLine ? 2 : 0;
            var x = center;
            for (var i = 1; used.Contains(x - offset) || used.Contains(x + offset); i++) x = center + 6d / i;
            used.Add(x - offset);
            used.Add(x + offset);
            return x;
        }

        void AddChannel(int generation) => channels[generation] = (channels.GetValueOrDefault(generation).Count + 1, 0);

        double Channel(int generation)
        {
            var (count, next) = channels[generation];
            channels[generation] = (count, next + 1);
            return generation * RowStep + CardHeight + (count == 1 ? 32 : 12 + 24d * next / (count - 1));
        }

        void Stem(double x, double y1, double y2, bool doubleLine)
        {
            if (!doubleLine) Line(x, y1, x, y2);
            else
            {
                Line(x - 2, y1, x - 2, y2);
                Line(x + 2, y1, x + 2, y2);
            }
        }

        void Line(double x1, double y1, double x2, double y2, bool dashed = false)
        {
            if (x1 != x2 || y1 != y2) segments.Add(new(x1, y1, x2, y2, dashed));
        }
    }
}
