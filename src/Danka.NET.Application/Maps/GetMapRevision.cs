using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record GetMapRevision(Guid Id) : IQuery<MapRevisionDetails?>;
