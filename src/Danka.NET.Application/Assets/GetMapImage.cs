using Zendiator;

namespace Danka.NET.Application.Assets;

public sealed record GetMapImage(Guid AssetId) : IQuery<MapImageData>;
