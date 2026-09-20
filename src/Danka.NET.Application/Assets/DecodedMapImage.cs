namespace Danka.NET.Application.Assets;

/// <summary>The caller owns and clears PngBytes after storage.</summary>
public sealed record DecodedMapImage(string OriginalMediaType, int OriginalWidth, int OriginalHeight, int Width, int Height, byte[] PngBytes)
{
    public override string ToString() => nameof(DecodedMapImage);
}
