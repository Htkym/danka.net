using System.Security.Cryptography;
using Danka.NET.Application.Assets;
using Danka.NET.Application.Common;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Danka.NET.UI.WinUI;

public sealed class MapImageCodec : IMapImageCodec
{
    public async ValueTask<DecodedMapImage> DecodeAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        if (bytes.Length is 0 or > MapImageService.MaxFileBytes) throw Invalid();
        byte[]? pixels = null;
        try
        {
            using var input = new InMemoryRandomAccessStream();
            using (var writer = input.AsStreamForWrite())
            {
                await writer.WriteAsync(bytes, cancellationToken);
                await writer.FlushAsync(cancellationToken);
                input.Seek(0);
                var decoder = await BitmapDecoder.CreateAsync(input).AsTask(cancellationToken);
                var codecId = decoder.DecoderInformation.CodecId;
                var mediaType = codecId == BitmapDecoder.PngDecoderId ? "image/png" : codecId == BitmapDecoder.JpegDecoderId ? "image/jpeg" : throw Invalid();
                if (decoder.PixelWidth > int.MaxValue || decoder.PixelHeight > int.MaxValue || decoder.OrientedPixelWidth > int.MaxValue || decoder.OrientedPixelHeight > int.MaxValue
                    || !MapImageService.ValidDimensions((int)decoder.PixelWidth, (int)decoder.PixelHeight)
                    || !MapImageService.ValidDimensions((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight)) throw Invalid();
                var provider = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform(),
                    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(cancellationToken);
                pixels = provider.DetachPixelData();
                if (pixels.LongLength != (long)decoder.OrientedPixelWidth * decoder.OrientedPixelHeight * 4) throw Invalid();
                // Composite premultiplied pixels onto white, so hidden RGB and alpha cannot travel into a visitor background.
                for (var index = 0; index < pixels.Length; index += 4)
                {
                    var white = 255 - pixels[index + 3];
                    pixels[index] = (byte)Math.Min(255, pixels[index] + white);
                    pixels[index + 1] = (byte)Math.Min(255, pixels[index + 1] + white);
                    pixels[index + 2] = (byte)Math.Min(255, pixels[index + 2] + white);
                    pixels[index + 3] = 255;
                }
                cancellationToken.ThrowIfCancellationRequested();
                using var output = new InMemoryRandomAccessStream();
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output).AsTask(cancellationToken);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, decoder.OrientedPixelWidth, decoder.OrientedPixelHeight, 96, 96, pixels);
                await encoder.FlushAsync().AsTask(cancellationToken);
                if (output.Size is 0 or > MapImageService.MaxFileBytes) throw Invalid();
                output.Seek(0);
                var result = new byte[(int)output.Size];
                try
                {
                    using var reader = output.AsStreamForRead();
                    await reader.ReadExactlyAsync(result, cancellationToken);
                    return new(mediaType, (int)decoder.PixelWidth, (int)decoder.PixelHeight, (int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight, result);
                }
                catch { CryptographicOperations.ZeroMemory(result); throw; }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (UseCaseException) { throw; }
        catch (Exception exception) when (exception is not OutOfMemoryException) { throw Invalid(); }
        finally { if (pixels is not null) CryptographicOperations.ZeroMemory(pixels); }
    }

    private static UseCaseException Invalid() => new("MAP_IMAGE_INVALID", "PNGまたはJPEGの画像を読み込めません。画像形式と寸法を確認してください。");
}
