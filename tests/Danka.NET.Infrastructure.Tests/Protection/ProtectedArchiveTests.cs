using System.IO.Compression;
using System.Security.Cryptography;
using Danka.NET.Infrastructure.Protection;

namespace Danka.NET.Infrastructure.Tests.Protection;

public sealed class ProtectedArchiveTests
{
    [Fact]
    public async Task RoundTripsMultiChunkAndEmptyFilesWhenConsumerStopsEarly()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var large = RandomNumberGenerator.GetBytes(4 * 1024 * 1024 + 17);
        try
        {
            var header = CreateHeader();
            await using var archive = new MemoryStream();
            await ProtectedArchive.WriteAsync(archive, header, key,
            [
                Entry("content/large.bin", large),
                Entry("content/empty.bin", [])
            ]);
            Assert.Equal(0, archive.Position);

            var received = new Dictionary<string, byte[]>();
            await ProtectedArchive.ReadAsync(archive, header, key, async (name, stream, cancellationToken) =>
            {
                if (name == "content/large.bin")
                {
                    var prefix = new byte[3];
                    await stream.ReadExactlyAsync(prefix, cancellationToken);
                    received.Add(name, prefix);
                    return;
                }

                await using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, cancellationToken);
                received.Add(name, copy.ToArray());
            });

            Assert.Equal(large[..3], received["content/large.bin"]);
            Assert.Empty(received["content/empty.bin"]);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(large);
        }
    }

    [Fact]
    public async Task RejectsTamperingWrongKeyHeaderTruncationMissingAndExtraEntries()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var wrongKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            var header = CreateHeader();
            var bytes = await WriteArchiveAsync(header, key);
            await Assert.ThrowsAnyAsync<Exception>(() => ReadIgnoringAsync(TamperChunk(bytes), header, key));
            await Assert.ThrowsAnyAsync<Exception>(() => ReadIgnoringAsync(bytes, header, wrongKey));
            await Assert.ThrowsAsync<InvalidDataException>(() => ReadIgnoringAsync(bytes, header with { ArchiveId = Guid.NewGuid() }, key));
            await Assert.ThrowsAnyAsync<Exception>(() => ReadIgnoringAsync(bytes[..^1], header, key));
            await Assert.ThrowsAsync<InvalidDataException>(() => ReadIgnoringAsync(RemoveChunk(bytes), header, key));
            await Assert.ThrowsAsync<InvalidDataException>(() => ReadIgnoringAsync(AddUnexpectedEntry(bytes), header, key));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(wrongKey);
        }
    }

    [Fact]
    public async Task CancellationClearsTheObservableDestination()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            await using var archive = new MemoryStream();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProtectedArchive.WriteAsync(archive, CreateHeader(), key,
                [Entry("content/file.bin", "contents"u8.ToArray())], cancellation.Token));
            Assert.Equal(0, archive.Length);
            Assert.Equal(0, archive.Position);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static ArchiveHeader CreateHeader() => new(1, ArchiveKind.PortableExport, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        ProtectedArchive.Profile, RandomNumberGenerator.GetBytes(AuthenticatedEnvelope.EnvelopeLengthForPlaintext(32)));

    private static ArchiveSourceEntry Entry(string name, byte[] contents) => new(name,
        async (destination, cancellationToken) => await destination.WriteAsync(contents, cancellationToken));

    private static async Task<byte[]> WriteArchiveAsync(ArchiveHeader header, byte[] key)
    {
        await using var archive = new MemoryStream();
        await ProtectedArchive.WriteAsync(archive, header, key, [Entry("content/file.bin", "contents"u8.ToArray())]);
        return archive.ToArray();
    }

    private static async Task ReadIgnoringAsync(byte[] bytes, ArchiveHeader header, byte[] key)
    {
        await using var archive = new MemoryStream(bytes, writable: false);
        await ProtectedArchive.ReadAsync(archive, header, key, static (_, _, _) => Task.CompletedTask);
    }

    private static byte[] TamperChunk(byte[] bytes) => UpdateArchive(bytes, archive =>
    {
        var entry = archive.GetEntry("chunks/00000000/00000000.aead")!;
        using var copy = new MemoryStream();
        using (var input = entry.Open()) input.CopyTo(copy);
        entry.Delete();
        var replacement = archive.CreateEntry("chunks/00000000/00000000.aead", CompressionLevel.NoCompression);
        using var output = replacement.Open();
        var encrypted = copy.ToArray();
        encrypted[^1] ^= 1;
        output.Write(encrypted);
    });

    private static byte[] RemoveChunk(byte[] bytes) => UpdateArchive(bytes,
        archive => archive.GetEntry("chunks/00000000/00000000.aead")!.Delete());

    private static byte[] AddUnexpectedEntry(byte[] bytes) => UpdateArchive(bytes, archive =>
    {
        using var output = archive.CreateEntry("content/unexpected.bin", CompressionLevel.NoCompression).Open();
        output.WriteByte(1);
    });

    private static byte[] UpdateArchive(byte[] bytes, Action<ZipArchive> update)
    {
        using var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true)) update(archive);
        return stream.ToArray();
    }
}
