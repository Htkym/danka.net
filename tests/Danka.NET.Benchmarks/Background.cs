using System.Buffers.Binary;
using System.IO.Compression;
using Danka.NET.Application.Assets;

namespace Danka.NET.Benchmarks;

internal sealed class Background : IMapImageCodec
{
    public const int Side = 2048;

    public ValueTask<DecodedMapImage> DecodeAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken) =>
        ValueTask.FromResult(new DecodedMapImage("image/png", Side, Side, Side, Side, bytes.ToArray()));

    public static byte[] Create()
    {
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk("IHDR"u8, [0, 0, 8, 0, 0, 0, 8, 0, 8, 2, 0, 0, 0]);
        using var pixels = new MemoryStream();
        using (var stream = new ZLibStream(pixels, CompressionLevel.NoCompression, leaveOpen: true))
        {
            var line = new byte[1 + Side * 3];
            for (var y = 0; y < Side; y++)
            {
                for (var x = 0; x < Side; x++)
                    line.AsSpan(1 + 3 * x, 3).Fill((byte)(x % 50 == 0 || y % 80 == 0 ? 180 : 250));
                stream.Write(line);
            }
        }
        Chunk("IDAT"u8, pixels.GetBuffer().AsSpan(0, (int)pixels.Length));
        Chunk("IEND"u8, []);
        return png.ToArray();

        void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
            png.Write(word);
            var start = (int)png.Position;
            png.Write(type);
            png.Write(data);
            uint crc = uint.MaxValue;
            foreach (var value in png.GetBuffer().AsSpan(start, type.Length + data.Length))
            {
                crc ^= value;
                for (int i = 0; i < 8; i++)
                    crc = (crc >> 1) ^ (0xedb88320u & (0u - (crc & 1)));
            }
            BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
            png.Write(word);
        }
    }
}
