using System.Security.Cryptography;

namespace Danka.NET.Application.Assets;

/// <summary>Private preview bytes. Dispose after the view has copied them into its image source.</summary>
public sealed class MapImageData(Guid assetId, int width, int height, byte[] pngBytes) : IDisposable
{
    public Guid AssetId { get; } = assetId;
    public int Width { get; } = width;
    public int Height { get; } = height;
    public ReadOnlyMemory<byte> PngBytes => pngBytes;
    public void Dispose() => CryptographicOperations.ZeroMemory(pngBytes);
}
