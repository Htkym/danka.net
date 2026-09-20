using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record GetMapDocument(Guid Id) : IQuery<MapDocumentDetails?>;
