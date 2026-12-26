using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Danka.NET.Infrastructure.Pdf;

internal static class MapPng
{
    internal static bool TryDraw(PdfPage page, byte[] png, int width, int height, XRect bounds, XRect clip, CancellationToken token)
    {
        if (png.AsSpan(24, 5) is not [8, 2, 0, 0, 0]) return false;
        var compressedLength = CollectImageData(png, token);
        if (compressedLength == 0) return false;
        var image = new PdfDictionary(page.Owner);
        image.Elements.SetName("/Type", "/XObject");
        image.Elements.SetName("/Subtype", "/Image");
        image.Elements.SetInteger("/Width", width);
        image.Elements.SetInteger("/Height", height);
        image.Elements.SetInteger("/BitsPerComponent", 8);
        image.Elements.SetName("/ColorSpace", "/DeviceRGB");
        image.Elements.SetName("/Filter", "/FlateDecode");
        var decode = new PdfDictionary(page.Owner);
        decode.Elements.SetInteger("/Columns", width);
        decode.Elements.SetInteger("/Colors", 3);
        decode.Elements.SetInteger("/Predictor", 15);
        image.Elements["/DecodeParms"] = decode;
        image.CreateStream(EncodeRows(png, compressedLength, width, height, token));
        page.Owner.Internals.AddObject(image);
        var objects = new PdfDictionary(page.Owner);
        page.Resources.Elements["/XObject"] = objects;
        objects.Elements.SetReference("/Map", image);
        var bottom = page.Height.Point;
        var paint = FormattableString.Invariant($"q {clip.X:F6} {bottom - clip.Bottom:F6} {clip.Width:F6} {clip.Height:F6} re W n {bounds.Width:F6} 0 0 {bounds.Height:F6} {bounds.X:F6} {bottom - bounds.Bottom:F6} cm /Map Do Q\n");
        page.Contents.PrependContent().CreateStream(Encoding.ASCII.GetBytes(paint));
        return true;
    }

    private static int CollectImageData(byte[] png, CancellationToken token)
    {
        var written = 0;
        for (var offset = 8; offset <= png.Length - 12;)
        {
            token.ThrowIfCancellationRequested();
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset));
            if (length < 0 || length > png.Length - offset - 12) throw new InvalidDataException();
            var chunk = png.AsSpan(offset + 4, length + 4);
            if (Crc32.HashToUInt32(chunk) != BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + length + 8))) throw new InvalidDataException();
            var kind = chunk[..4];
            if (kind.SequenceEqual("IEND"u8))
            {
                if (written == 0 || length != 0 || offset + 12 != png.Length) throw new InvalidDataException();
                return written;
            }
            if (kind.SequenceEqual("IDAT"u8))
            {
                chunk[4..].CopyTo(png.AsSpan(written));
                written += length;
            }
            else if (offset != 8 && (kind[0] < 'a' || kind.SequenceEqual("tRNS"u8)))
            {
                if (written != 0) throw new InvalidDataException();
                return 0;
            }
            offset += length + 12;
        }
        throw new InvalidDataException();
    }

    private static byte[] EncodeRows(byte[] png, int length, int width, int height, CancellationToken token)
    {
        using var input = new MemoryStream(png, 0, length);
        using var decoder = new ZLibStream(input, CompressionMode.Decompress);
        var row = new byte[width * 3 + 1];
        using var output = new MemoryStream(length + 8192);
        var level = Compression(png.AsSpan(0, length), width * height);
        try
        {
            using (var encoder = new ZLibStream(output, level, leaveOpen: true))
            {
                for (var i = 0; i < height; i++)
                {
                    token.ThrowIfCancellationRequested();
                    decoder.ReadExactly(row);
                    if (row[0] > 4) throw new InvalidDataException();
                    encoder.Write(row);
                }
                if (decoder.ReadByte() != -1) throw new InvalidDataException();
            }
            return output.ToArray();
        }
        finally { Array.Clear(row); Array.Clear(output.GetBuffer()); }
    }

    private static CompressionLevel Compression(ReadOnlySpan<byte> imageData, int pixels)
    {
        if (imageData.Length < pixels * 2) return CompressionLevel.Fastest;
        var sample = imageData[..Math.Min(imageData.Length, 32768)];
        using var output = new MemoryStream();
        using (var probe = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true)) probe.Write(sample);
        Array.Clear(output.GetBuffer());
        return output.Length < sample.Length * 0.9 ? CompressionLevel.Fastest : CompressionLevel.NoCompression;
    }
}
