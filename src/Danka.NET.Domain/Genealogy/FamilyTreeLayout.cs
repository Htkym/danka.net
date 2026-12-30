using Danka.NET.Domain.Common;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Domain.Genealogy;

public sealed record FamilyCard(FamilyMember Member, double X, double Y, int Generation);
public readonly record struct FamilySegment(double X1, double Y1, double X2, double Y2, bool Dashed = false);
public readonly record struct FamilyLabel(string Text, double X, double Y);

public sealed partial record FamilyTreeLayout(double Width, double Height, IReadOnlyDictionary<Guid, FamilyCard> Cards,
    IReadOnlyList<FamilySegment> Segments, IReadOnlyList<FamilyLabel> Labels, double? UnlinkedHeadingY)
{
    public const double CardWidth = 236;
    public const double CardHeight = 96;
    private const double CoupleStep = CardWidth + 24;
    private const double Gap = 32;
    private const double RowStep = CardHeight + 64;

    public static FamilyTreeLayout Calculate(IReadOnlyList<FamilyMember> members, IReadOnlyList<FamilyConnection> links)
    {
        var people = members.OrderBy(m => DateKey(m.BirthDate)).ThenBy(m => DateKey(m.DeathDate))
            .ThenBy(m => m.CreatedAtUtc).ThenBy(m => m.Id).ToArray();
        var rank = people.Select((m, index) => (m.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index);
        var visible = links.Where(l => rank.ContainsKey(l.FirstPersonId) && rank.ContainsKey(l.SecondPersonId))
            .OrderBy(l => l.LineageKind).ThenBy(l => l.FirstPersonId).ThenBy(l => l.SecondPersonId).ToArray();
        if (FamilyTreeGraph.Validate(visible) is { } issue) throw new DomainValidationException([issue]);

        var parents = visible.Where(l => l.Kind == KinshipKind.ParentChild).ToArray();
        var spouses = visible.Where(l => l.Kind == KinshipKind.Spouse).ToArray();
        var units = Arrange(visible, parents, spouses, rank);
        var cards = new Dictionary<Guid, FamilyCard>();
        foreach (var unit in units)
            for (var i = 0; i < unit.Members.Count; i++)
            {
                var id = unit.Members[i];
                cards.Add(id, new(people[rank[id]], unit.X + i * CoupleStep, unit.Generation * RowStep, unit.Generation));
            }

        List<FamilySegment> segments = [];
        List<FamilyLabel> labels = [];
        var width = cards.Count == 0 ? 0 : cards.Values.Max(c => c.X) + CardWidth;
        var height = cards.Count == 0 ? 0 : cards.Values.Max(c => c.Y) + CardHeight;
        width = Connect(cards, parents, spouses, segments, labels, width);
        foreach (var segment in segments) height = Math.Max(height, Math.Max(segment.Y1, segment.Y2));

        double? heading = null;
        if (people.Length > cards.Count)
        {
            heading = cards.Count == 0 ? 0 : height + 48;
            var index = 0;
            foreach (var member in people.Where(m => !cards.ContainsKey(m.Id)).OrderByDescending(m => m.IsRepresentative))
            {
                double x = index % 3 * (CardWidth + Gap);
                var y = heading.Value + 36 + index / 3 * (CardHeight + 24);
                cards.Add(member.Id, new(member, x, y, -1));
                width = Math.Max(width, x + CardWidth);
                height = y + CardHeight;
                index++;
            }
        }
        return new(width, height, cards, segments, labels, heading);
    }

    private static (int, int, int) DateKey(HistoricalDate? date) =>
        (date?.GregorianYear ?? 10000, date?.Month ?? 13, date?.Day ?? 32);

    private sealed class Unit(Guid id)
    {
        public List<Guid> Members { get; } = [id];
        public HashSet<Unit> Parents { get; } = [];
        public HashSet<Unit> Children { get; } = [];
        public List<Unit> Branches { get; } = [];
        public Dictionary<int, (double Left, double Right)> Contour { get; set; } = [];
        public int Generation { get; set; }
        public (int Order, int Rank) Key { get; set; }
        public double X { get; set; }
        public double Shift { get; set; }
        public double Anchor { get; set; }
        public double Center(Guid person) => Members.IndexOf(person) * CoupleStep + CardWidth / 2;
        public double Alignment => X + Shift + Anchor;
    }

    private static Unit[] Arrange(FamilyConnection[] links, FamilyConnection[] parents, FamilyConnection[] spouses,
        Dictionary<Guid, int> rank)
    {
        var owner = links.SelectMany(l => new[] { l.FirstPersonId, l.SecondPersonId })
            .Distinct().ToDictionary(id => id, id => new Unit(id));
        foreach (var link in parents)
        {
            var parent = owner[link.FirstPersonId];
            var child = owner[link.SecondPersonId];
            parent.Children.Add(child);
            child.Parents.Add(parent);
        }

        var partners = new Dictionary<Guid, List<(Guid Id, LineageKind Kind)>>();
        foreach (var link in spouses)
        {
            var a = owner[link.FirstPersonId];
            var b = owner[link.SecondPersonId];
            if (a != b)
            {
                if (Reaches(a, b) || Reaches(b, a)) continue;
                foreach (var member in b.Members) owner[member] = a;
                a.Members.AddRange(b.Members);
                foreach (var parent in b.Parents)
                {
                    parent.Children.Remove(b);
                    parent.Children.Add(a);
                    a.Parents.Add(parent);
                }
                foreach (var child in b.Children)
                {
                    child.Parents.Remove(b);
                    child.Parents.Add(a);
                    a.Children.Add(child);
                }
            }
            AddPartner(link.FirstPersonId, link.SecondPersonId, link.LineageKind);
            AddPartner(link.SecondPersonId, link.FirstPersonId, link.LineageKind);
        }

        var units = owner.Values.Distinct().ToArray();
        var ready = new Queue<Unit>(units.Where(unit => unit.Parents.Count == 0));
        while (ready.TryDequeue(out var unit))
        {
            if (unit.Members.Count > 1) ArrangePartners(unit);
            unit.Key = (0, rank[unit.Members[0]]);
            foreach (var child in unit.Children)
            {
                child.Generation = Math.Max(child.Generation, unit.Generation + 1);
                child.Parents.Remove(unit);
                if (child.Parents.Count == 0) ready.Enqueue(child);
            }
        }

        foreach (var group in parents.GroupBy(l => owner[l.SecondPersonId]))
        {
            var child = group.Key;
            var anchor = group.Where(l => owner[l.FirstPersonId].Generation == child.Generation - 1)
                .GroupBy(l => (Parent: owner[l.FirstPersonId], Child: l.SecondPersonId))
                .OrderByDescending(g => g.Count()).ThenBy(g => g.First().LineageKind)
                .ThenBy(g => rank[g.Key.Child]).ThenBy(g => g.Key.Parent.Key).First();
            var parent = anchor.Key.Parent;
            child.Key = (anchor.Min(l => l.SortOrder), rank[anchor.Key.Child]);
            child.Anchor = child.Center(anchor.Key.Child) - anchor.Average(l => parent.Center(l.FirstPersonId));
            parent.Branches.Add(child);
        }

        Array.Sort(units, (a, b) => a.Generation.CompareTo(b.Generation));
        for (var i = units.Length - 1; i >= 0; i--)
        {
            var unit = units[i];
            if (unit.Branches.Count > 0)
            {
                unit.Branches.Sort((a, b) => a.Key.CompareTo(b.Key));
                unit.Contour = Pack(unit.Branches);
                unit.X = (unit.Branches[0].Alignment + unit.Branches[^1].Alignment) / 2;
            }
            unit.Contour.Add(unit.Generation, (unit.X, unit.X + (unit.Members.Count - 1) * CoupleStep + CardWidth));
        }
        var roots = units.Where(u => u.Generation == 0).OrderBy(u => u.Key).ToArray();
        if (roots.Length == 0) return [];
        var left = Pack(roots).Values.Min(row => row.Left);
        foreach (var root in roots) root.Shift -= left;
        foreach (var unit in units)
        {
            unit.X += unit.Shift;
            foreach (var branch in unit.Branches) branch.Shift += unit.Shift;
        }
        return units;

        void AddPartner(Guid person, Guid partner, LineageKind kind)
        {
            if (!partners.TryGetValue(person, out var list)) partners[person] = list = [];
            list.Add((partner, kind));
        }

        void ArrangePartners(Unit unit)
        {
            var remaining = unit.Members.OrderBy(id => partners[id].Count)
                .ThenByDescending(id => partners[id][0].Kind).ThenBy(id => rank[id]).ToList();
            unit.Members.Clear();
            var current = remaining[0];
            while (remaining.Count > 0)
            {
                unit.Members.Add(current);
                remaining.Remove(current);
                if (remaining.Count > 0)
                    current = partners[current].Where(p => remaining.Contains(p.Id))
                        .OrderBy(p => p.Kind).ThenBy(p => rank[p.Id]).Select(p => p.Id).FirstOrDefault(remaining[0]);
            }
        }
    }

    private static bool Reaches(Unit start, Unit target)
    {
        if (start.Children.Count == 0 || target.Parents.Count == 0) return false;
        var seen = new HashSet<Unit>();
        var pending = new Stack<Unit>();
        pending.Push(start);
        while (pending.TryPop(out var unit))
        {
            if (unit == target) return true;
            if (seen.Add(unit))
                foreach (var child in unit.Children) pending.Push(child);
        }
        return false;
    }

    private static Dictionary<int, (double Left, double Right)> Pack(IReadOnlyList<Unit> siblings)
    {
        var rows = siblings[0].Contour;
        for (var i = 1; i < siblings.Count; i++)
        {
            var next = siblings[i];
            var shift = double.NegativeInfinity;
            foreach (var (depth, row) in next.Contour)
                if (rows.TryGetValue(depth, out var previous))
                    shift = Math.Max(shift, previous.Right + Gap - row.Left);
            next.Shift = shift;
            foreach (var (depth, row) in next.Contour)
                rows[depth] = (rows.TryGetValue(depth, out var previous) ? previous.Left : row.Left + shift, row.Right + shift);
        }
        return rows;
    }
}
