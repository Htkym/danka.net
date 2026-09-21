using Zendiator;

namespace Danka.NET.Application.Maps;

public sealed record GetPublishedMapTargets(Guid BurialSpaceId) : IQuery<PublishedMapTargets>;
