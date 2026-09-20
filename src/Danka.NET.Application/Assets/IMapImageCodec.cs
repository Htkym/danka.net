namespace Danka.NET.Application.Assets;

/// <summary>Decodes bounded PNG/JPEG input and creates an oriented sRGB PNG from pixels, without copying metadata.</summary>
public interface IMapImageCodec
{
    ValueTask<DecodedMapImage> DecodeAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken);
}
