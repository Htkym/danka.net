using CsCheck;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Records;

namespace Danka.NET.Domain.Tests;

public sealed class FamilyTreeTests
{
    [Fact]
    public void Parent_child_and_spouse_conflicts_are_rejected_in_both_directions()
    {
        Assert.Equal("KINSHIP_INVALID", FamilyTreeGraph.Validate([Parent(1, 1)])?.Code);
        Assert.Equal("KINSHIP_DUPLICATE", FamilyTreeGraph.Validate([Spouse(1, 2), Spouse(2, 1, former: true)])?.Code);
        Assert.Equal("KINSHIP_DUPLICATE", FamilyTreeGraph.Validate([Parent(1, 2), Parent(1, 2, adopted: true)])?.Code);
        Assert.Equal("KINSHIP_CONFLICT", FamilyTreeGraph.Validate([Parent(1, 2), Spouse(2, 1)])?.Code);
        Assert.Equal("KINSHIP_CONFLICT", FamilyTreeGraph.Validate([Spouse(2, 1), Parent(1, 2)])?.Code);
        FamilyConnection[] parents = [Parent(1, 5), Parent(2, 5), Parent(3, 5, true), Parent(4, 5, true)];
        Assert.Null(FamilyTreeGraph.Validate(parents));
        Assert.Equal("KINSHIP_TOO_MANY_PARENTS", FamilyTreeGraph.Validate([.. parents, Parent(6, 5)])?.Code);
        Assert.Equal("KINSHIP_TOO_MANY_PARENTS", FamilyTreeGraph.Validate([Parent(1, 5), Parent(2, 5), Parent(6, 5)])?.Code);
    }

    [Fact]
    public void Suggestions_use_only_unconnected_members_with_unambiguous_roles_in_the_selected_household()
    {
        FamilyMember[] people = [Member(1) with { IsRepresentative = true }, Member(2, "父"), Member(3, " 妻　"),
            Member(4, "長男"), Member(5, "養女"), Member(6, "祖母"), Member(7, "母"), Member(8, "子") with { IsExternal = true }];
        FamilyConnection[] links = [Parent(7, 6)];
        var suggestions = FamilyTreeGraph.Suggest(people, links);
        Assert.Equal([Parent(2, 1), Spouse(1, 3), Parent(1, 4), Parent(1, 5, true)], suggestions);
        Assert.Empty(FamilyTreeGraph.Suggest(people, [.. links, .. suggestions]));
        Assert.Empty(FamilyTreeGraph.Suggest(people[1..], links));
    }

    [Fact]
    public void Remarriage_centers_the_common_children_under_their_parents_and_orders_siblings()
    {
        FamilyMember[] people = [Member(1), Member(2), Member(3), Member(4), Member(5) with { BirthDate = Year(1980) },
            Member(6) with { BirthDate = Year(1970) }, Member(7)];
        FamilyConnection[] links = [Spouse(2, 3), Spouse(2, 1, true), Parent(2, 4, order: -1), Parent(3, 4, order: -1),
            Parent(2, 5), Parent(3, 5), Parent(2, 6), Parent(3, 6), Parent(6, 7, true)];
        var result = FamilyTreeLayout.Calculate(people, links);
        double X(int number) => result.Cards[Id(number)].X;
        Assert.Equal(260, X(2) - X(1));
        Assert.Equal(260, X(3) - X(2));
        Assert.True(X(4) < X(6) && X(6) < X(5));
        Assert.Equal((X(2) + X(3)) / 2, (X(4) + X(5)) / 2);
        Assert.Equal("養子", Assert.Single(result.Labels).Text);
        Assert.Single(result.Segments, s => s.Dashed);
        Assert.Equal(2, result.Segments.Count(s => s.X1 == X(2) + 236 && s.X2 == X(3)));
    }

    [Fact]
    public void Later_spouse_generations_propagate_to_children_but_cannot_reverse_ancestry()
    {
        var members = Enumerable.Range(1, 5).Select(i => Member(i)).ToArray();
        var layout = FamilyTreeLayout.Calculate(members,
            [Parent(1, 2), Parent(2, 3), Spouse(3, 4), Parent(4, 5), Spouse(1, 3, true)]);
        Assert.Equal(2, layout.Cards[Id(3)].Generation);
        Assert.Equal(2, layout.Cards[Id(4)].Generation);
        Assert.Equal(3, layout.Cards[Id(5)].Generation);
        Assert.Contains(layout.Segments, segment => segment.Dashed);
    }

    [Fact]
    public void Unlinked_members_wrap_under_the_tree_even_when_there_are_no_links()
    {
        var people = Enumerable.Range(1, 6).Select(i => Member(i)).ToArray();
        var unlinked = FamilyTreeLayout.Calculate(people, []);
        Assert.Equal(0, unlinked.UnlinkedHeadingY);
        Assert.True(unlinked.Cards[Id(4)].Y > unlinked.Cards[Id(1)].Y + 96);
        var partial = FamilyTreeLayout.Calculate(people, [Parent(1, 2)]);
        Assert.True(partial.UnlinkedHeadingY > partial.Cards[Id(2)].Y + 96);
        Assert.All(people.Skip(2), m => Assert.True(partial.Cards[m.Id].Y > partial.UnlinkedHeadingY));
    }

    [Fact]
    public void Generated_lineages_reject_a_link_back_to_any_ancestor()
    {
        Gen.Select(Gen.Bool.Array[2, 60], Gen.Int[0, 59]).Sample((adopted, choice) =>
        {
            var links = Enumerable.Range(1, adopted.Length - 1).Select(i => Parent(i, i + 1, adopted[i - 1])).ToList();
            Assert.Null(FamilyTreeGraph.Validate(links));
            links.Add(Parent(adopted.Length, 1 + choice % (adopted.Length - 1), adopted[^1]));
            Assert.Equal("KINSHIP_CYCLE", FamilyTreeGraph.Validate(links)?.Code);
        }, iter: 10_000);
    }

    [Fact]
    public void Generated_families_keep_cards_separate_in_generation_order_and_routes_outside_cards()
    {
        Gen.Select(Gen.Int[0, 59], Gen.Int[0, 59], Gen.Int[0, 59], Gen.Byte).Array[1, 60].Sample(input =>
        {
            var people = Enumerable.Range(1, input.Length).Select(i => Member(i)).ToArray();
            List<FamilyConnection> links = [];
            for (var i = 1; i < input.Length; i++)
            {
                var (first, second, partner, bits) = input[i];
                var a = first % i + 1;
                var b = second % i + 1;
                var c = partner % i + 1;
                if ((bits & 1) != 0) links.Add(Parent(a, i + 1, (bits & 8) != 0, bits % 3));
                if ((bits & 2) != 0 && b != a) links.Add(Parent(b, i + 1, (bits & 16) != 0));
                if ((bits & 4) != 0 && c != a && c != b) links.Add(Spouse(c, i + 1, (bits & 32) != 0));
            }

            var layout = FamilyTreeLayout.Calculate(people, links);
            var reversed = FamilyTreeLayout.Calculate(people.Reverse().ToArray(), links.AsEnumerable().Reverse().ToArray());
            Assert.True(layout.Cards.SequenceEqual(reversed.Cards) && layout.Segments.SequenceEqual(reversed.Segments));
            Assert.Equal(people.Length, layout.Cards.Count);
            foreach (var link in links)
                if (link.Kind == KinshipKind.ParentChild)
                    Assert.True(layout.Cards[link.SecondPersonId].Y >= layout.Cards[link.FirstPersonId].Y + 160);

            foreach (var line in layout.Segments)
                Assert.True(line.X1 == line.X2 || line.Y1 == line.Y2);
            foreach (var column in layout.Segments.Where(s => s.X1 == s.X2).GroupBy(s => s.X1))
            {
                var end = 0d;
                foreach (var segment in column.OrderBy(s => Math.Min(s.Y1, s.Y2)))
                {
                    Assert.True(end <= Math.Min(segment.Y1, segment.Y2));
                    end = Math.Max(segment.Y1, segment.Y2);
                }
            }
            foreach (var card in layout.Cards.Values)
            {
                Assert.True(card.X >= 0 && card.Y >= 0 && card.X + 236 <= layout.Width && card.Y + 96 <= layout.Height);
                foreach (var other in layout.Cards.Values)
                    if (card.Member.Id != other.Member.Id && Math.Abs(card.X - other.X) < 236 && Math.Abs(card.Y - other.Y) < 96)
                        Assert.Fail("Two cards overlap.");
                foreach (var line in layout.Segments)
                    if (Math.Max(line.X1, line.X2) > card.X && Math.Min(line.X1, line.X2) < card.X + 236 &&
                        Math.Max(line.Y1, line.Y2) > card.Y && Math.Min(line.Y1, line.Y2) < card.Y + 96)
                        Assert.Fail("A connection crosses a card.");
            }
        }, iter: 10_000);
    }

    private static Guid Id(int number) => new(number, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    private static FamilyMember Member(int i, string? relation = null) =>
        new(Id(i), $"人物{i}", null, null, null, null, null, null, relation, DateTimeOffset.UnixEpoch, false, false);
    private static HistoricalDate Year(int year) => new() { GregorianYear = year, Precision = DatePrecision.Year };
    private static FamilyConnection Parent(int parent, int child, bool adopted = false, int order = 0) =>
        new(Guid.Empty, Id(parent), Id(child), KinshipKind.ParentChild, adopted ? LineageKind.Adopted : LineageKind.Standard, order);
    private static FamilyConnection Spouse(int a, int b, bool former = false) =>
        new(Guid.Empty, Id(a), Id(b), KinshipKind.Spouse, former ? LineageKind.FormerSpouse : LineageKind.Standard);
}
