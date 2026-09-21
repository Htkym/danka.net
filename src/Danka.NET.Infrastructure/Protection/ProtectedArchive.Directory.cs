using System.Buffers.Binary;

namespace Danka.NET.Infrastructure.Protection;

internal static partial class ProtectedArchive
{
    // Bound both the declared count and the actual central records before ZipArchive allocates its entry objects.
    // This is the application's single-disk, comment-free ZIP profile, including ZIP64 offsets/counts.
    private static void ValidateDirectory(Stream source, CancellationToken token)
    {
        const int maximumEntries = MaxChunks + 2;
        const int maximumRecordLength = 46 + 64 + 64;
        if (source.Length < 22 || source.Length > MaxPlaintextLength + MaxManifestLength + MaxHeaderLength + maximumEntries * 512L)
            throw new InvalidDataException("Archive container size exceeds its limit.");
        Span<byte> buffer = stackalloc byte[56];
        var boundary = source.Length - 22;
        ReadAt(boundary, buffer[..22]);
        if (U32(buffer) != 0x06054b50 || U16(buffer[4..]) != 0 || U16(buffer[6..]) != 0 || U16(buffer[20..]) != 0)
            throw InvalidDirectory();
        var diskEntries = U16(buffer[8..]);
        long entries = U16(buffer[10..]);
        long directoryLength = U32(buffer[12..]);
        long directoryOffset = U32(buffer[16..]);
        if (diskEntries != entries) throw InvalidDirectory();
        if (entries == ushort.MaxValue || directoryLength == uint.MaxValue || directoryOffset == uint.MaxValue)
        {
            var locatorOffset = boundary - 20;
            ReadAt(locatorOffset, buffer[..20]);
            if (U32(buffer) != 0x07064b50 || U32(buffer[4..]) != 0 || U32(buffer[16..]) != 1) throw InvalidDirectory();
            var recordOffset = I64(buffer[8..]);
            if (recordOffset > locatorOffset || locatorOffset - recordOffset is < 56 or > 56 + MaxHeaderLength) throw InvalidDirectory();
            ReadAt(recordOffset, buffer);
            if (U32(buffer) != 0x06064b50 || I64(buffer[4..]) != locatorOffset - recordOffset - 12 || U32(buffer[16..]) != 0 || U32(buffer[20..]) != 0)
                throw InvalidDirectory();
            entries = I64(buffer[32..]);
            if (I64(buffer[24..]) != entries) throw InvalidDirectory();
            directoryLength = I64(buffer[40..]); directoryOffset = I64(buffer[48..]); boundary = recordOffset;
        }
        if (entries < 2 || entries > maximumEntries) throw new InvalidDataException("Archive directory entry limit exceeded.");
        if (directoryLength < entries * 46 || directoryLength > entries * maximumRecordLength || directoryLength > boundary ||
            directoryOffset != boundary - directoryLength) throw InvalidDirectory();

        source.Position = directoryOffset;
        long observed = 0;
        while (source.Position < boundary)
        {
            token.ThrowIfCancellationRequested();
            if (++observed > entries || boundary - source.Position < 46) throw InvalidDirectory();
            source.ReadExactly(buffer[..46]);
            if (U32(buffer) != 0x02014b50 || U16(buffer[34..]) != 0) throw InvalidDirectory();
            var nameLength = U16(buffer[28..]); var extraLength = U16(buffer[30..]); var commentLength = U16(buffer[32..]);
            if (nameLength is < 1 or > 64 || extraLength > 64 || commentLength != 0 || nameLength + extraLength > boundary - source.Position)
                throw InvalidDirectory();
            source.Position += nameLength + extraLength;
        }
        if (observed != entries || source.Position != boundary) throw InvalidDirectory();
        source.Position = 0;

        void ReadAt(long position, Span<byte> destination)
        {
            token.ThrowIfCancellationRequested();
            if (position < 0 || position > source.Length - destination.Length) throw InvalidDirectory();
            source.Position = position;
            source.ReadExactly(destination);
        }
    }

    private static ushort U16(ReadOnlySpan<byte> value) => BinaryPrimitives.ReadUInt16LittleEndian(value);
    private static uint U32(ReadOnlySpan<byte> value) => BinaryPrimitives.ReadUInt32LittleEndian(value);
    private static long I64(ReadOnlySpan<byte> value)
    {
        var unsigned = BinaryPrimitives.ReadUInt64LittleEndian(value);
        return unsigned <= long.MaxValue ? (long)unsigned : throw InvalidDirectory();
    }
    private static InvalidDataException InvalidDirectory() => new("Invalid or unsupported archive directory.");
}
