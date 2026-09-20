using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record GetMapDiagnostics(Guid RevisionId) : IQuery<IReadOnlyList<MapDiagnostic>>;
