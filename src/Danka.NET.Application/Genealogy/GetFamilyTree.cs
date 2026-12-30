using Danka.NET.Domain.Genealogy;
using Danka.NET.Domain.Records;
using Zendiator;

namespace Danka.NET.Application.Genealogy;

public sealed record GetFamilyTree(Guid? HouseholdId, Guid? PersonId = null, bool IncludeRelatives = false) : IQuery<FamilyTree>;

public sealed record FamilyTree(Guid? HouseholdId, string Title, string? HouseholdCode, long ContentChangeSequence,
    IReadOnlyList<FamilyMember> Members, IReadOnlyList<KinshipLinkDetails> Links)
{
    public IReadOnlyList<FamilyConnection> Connections { get; } = Links.Select(link => link.ToConnection()).ToArray();
    public override string ToString() => nameof(FamilyTree);
}

[Handler]
public sealed class GetFamilyTreeHandler(GenealogyService service) : IQueryHandler<GetFamilyTree, FamilyTree>
{
    public ValueTask<FamilyTree> HandleAsync(GetFamilyTree request, CancellationToken cancellationToken) =>
        service.GetAsync(request, cancellationToken);
}

public interface IGenealogyRepository
{
    ValueTask<Guid?> HouseholdForAsync(Guid personId, CancellationToken token);
    ValueTask<IReadOnlyList<FamilyMember>> MembersAsync(Guid? householdId, Guid[] people, CancellationToken token);
    ValueTask<IReadOnlyList<KinshipLink>> LinksAsync(Guid[] people, CancellationToken token);
    ValueTask<IReadOnlyList<FamilyConnection>> ConnectionsAsync(CancellationToken token);
    ValueTask<KinshipLink?> FindAsync(Guid id, CancellationToken token);
    void Add(KinshipLink link);
}
