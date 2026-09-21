namespace Danka.NET.Application.Maps;

public sealed record PublishedMapTarget(Guid DocumentId, string InternalNameRaw, Guid PublishedRevisionId, Guid ShapeId)
{
    public override string ToString() => nameof(PublishedMapTarget);
}
