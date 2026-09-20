using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record GetMaps(Guid? BurialSiteId = null) : IQuery<IReadOnlyList<MapDocumentDetails>>;
