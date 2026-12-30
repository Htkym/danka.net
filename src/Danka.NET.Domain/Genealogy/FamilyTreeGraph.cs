using Danka.NET.Domain.Common;
using Danka.NET.Domain.Records;

namespace Danka.NET.Domain.Genealogy;

public static class FamilyTreeGraph
{
    public static DomainIssue? Validate(IReadOnlyList<FamilyConnection> links)
    {
        var pairs = new Dictionary<(Guid, Guid), KinshipKind>();
        var children = new Dictionary<Guid, List<Guid>>();
        var parents = new Dictionary<Guid, (int Standard, int Adopted)>();
        foreach (var link in links)
        {
            var first = link.FirstPersonId;
            var second = link.SecondPersonId;
            if (first == Guid.Empty || second == Guid.Empty || first == second ||
                !Enum.IsDefined(link.Kind) || !Enum.IsDefined(link.LineageKind) ||
                (link.Kind == KinshipKind.Spouse ? link.LineageKind == LineageKind.Adopted : link.LineageKind == LineageKind.FormerSpouse))
                return new("KINSHIP_INVALID", nameof(links), "つなぐ相手と続柄を確認してください。");

            if (pairs.TryGetValue((first, second), out var kind) || pairs.TryGetValue((second, first), out kind))
            {
                if (kind != link.Kind)
                    return new("KINSHIP_CONFLICT", nameof(links), "親子として登録されている相手を配偶者には設定できません。");
                if (kind == KinshipKind.ParentChild && pairs.ContainsKey((second, first))) return Cycle();
                return new("KINSHIP_DUPLICATE", nameof(links), "このつながりはすでに登録されています。");
            }
            pairs.Add((first, second), link.Kind);
            if (link.Kind != KinshipKind.ParentChild) continue;

            if (!children.TryGetValue(first, out var list)) children[first] = list = [];
            list.Add(second);
            var counts = parents.GetValueOrDefault(second);
            if (link.LineageKind == LineageKind.Adopted) counts.Adopted++;
            else counts.Standard++;
            if (counts.Standard > 2 || counts.Adopted > 2)
                return new("KINSHIP_TOO_MANY_PARENTS", nameof(links), "親は実父母と養父母をそれぞれ2人まで登録できます。");
            parents[second] = counts;
        }

        var incoming = parents.ToDictionary(pair => pair.Key, pair => pair.Value.Standard + pair.Value.Adopted);
        var roots = new Queue<Guid>(children.Keys.Where(id => !incoming.ContainsKey(id)));
        while (roots.TryDequeue(out var id))
        {
            if (!children.TryGetValue(id, out var descendants)) continue;
            foreach (var child in descendants)
                if (--incoming[child] == 0) roots.Enqueue(child);
        }
        return incoming.Values.Any(count => count > 0) ? Cycle() : null;

        static DomainIssue Cycle() => new("KINSHIP_CYCLE", nameof(links), "親子関係が逆転または循環しています。親と子の向きを確認してください。");
    }

    public static IReadOnlyList<FamilyConnection> Suggest(IReadOnlyList<FamilyMember> members, IReadOnlyList<FamilyConnection> links)
    {
        var representatives = members.Where(m => m.IsRepresentative && !m.IsExternal).ToArray();
        if (representatives.Length != 1) return [];
        var head = representatives[0].Id;
        var connected = new HashSet<Guid>();
        foreach (var link in links)
        {
            connected.Add(link.FirstPersonId);
            connected.Add(link.SecondPersonId);
        }
        var candidates = new List<FamilyConnection>();
        var parentCounts = links.Where(l => l.Kind == KinshipKind.ParentChild && l.SecondPersonId == head)
            .GroupBy(l => l.LineageKind).ToDictionary(g => g.Key, g => g.Count());
        foreach (var member in members.OrderBy(m => m.CreatedAtUtc).ThenBy(m => m.Id))
        {
            if (member.IsExternal || member.Id == head || connected.Contains(member.Id)) continue;
            var id = member.Id;
            FamilyConnection? candidate = member.RelationshipRaw?.Trim() switch
            {
                "父" or "母" or "実父" or "実母" => new(Guid.Empty, id, head, KinshipKind.ParentChild, LineageKind.Standard),
                "養父" or "養母" => new(Guid.Empty, id, head, KinshipKind.ParentChild, LineageKind.Adopted),
                "夫" or "妻" or "配偶者" => new(Guid.Empty, head, id, KinshipKind.Spouse, LineageKind.Standard),
                "元夫" or "元妻" or "前夫" or "前妻" or "前配偶者" => new(Guid.Empty, head, id, KinshipKind.Spouse, LineageKind.FormerSpouse),
                "子" or "子供" or "子ども" or "息子" or "娘" or "長男" or "長女" or "次男" or "次女" or
                "二男" or "二女" or "三男" or "三女" or "四男" or "四女" or "五男" or "五女" =>
                    new(Guid.Empty, head, id, KinshipKind.ParentChild, LineageKind.Standard),
                "養子" or "養女" or "婿養子" => new(Guid.Empty, head, id, KinshipKind.ParentChild, LineageKind.Adopted),
                _ => null
            };
            if (candidate is null) continue;
            if (candidate.Kind == KinshipKind.ParentChild && candidate.SecondPersonId == head)
            {
                var count = parentCounts.GetValueOrDefault(candidate.LineageKind);
                if (count >= 2) continue;
                parentCounts[candidate.LineageKind] = count + 1;
            }
            candidates.Add(candidate);
        }
        return candidates;
    }
}
