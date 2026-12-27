using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Danka.NET.Infrastructure.Protection;

/// <summary>Reads and writes the bounded encrypted ZIP container used for backups and portable exports.</summary>
internal static partial class ProtectedArchive
{
    private const int FormatVersion = 1;
    internal const string Profile = "aes256gcm-chunks-v1";
    private const int MaxHeaderLength = 64 * 1024;
    private const int MaxManifestLength = 32 * 1024 * 1024;
    private const int ChunkLength = 4 * 1024 * 1024;
    private const int MaxFiles = 100_000;
    private const int MaxChunks = 200_000;
    private const long MaxPlaintextLength = 64L * 1024 * 1024 * 1024;
    private const string HeaderEntryName = "header.json";
    private const string ManifestEntryName = "manifest.aead";
    private static readonly byte[] ManifestContextSuffix = "/manifest"u8.ToArray();

    public static async Task WriteAsync(Stream destination, ArchiveHeader header, ReadOnlyMemory<byte> key,
        IReadOnlyList<ArchiveSourceEntry> entries, CancellationToken cancellationToken = default)
    {
        ValidateDestination(destination);
        ValidateHeader(header);
        ValidateKey(key);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > MaxFiles) throw new ArgumentOutOfRangeException(nameof(entries));

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry is null) throw new ArgumentException("Archive entries cannot contain null values.", nameof(entries));
            ValidateLogicalName(entry.Name);
            if (entry.WriteAsync is null || !names.Add(entry.Name)) throw new ArgumentException("Archive entry names must be unique.", nameof(entries));
        }

        var headerBytes = SerializeHeader(header);
        var headerHash = SHA256.HashData(headerBytes);
        try
        {
            destination.Position = 0;
            destination.SetLength(0);
            try
            {
                using (var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true))
                {
                    await WriteEntryAsync(archive, HeaderEntryName, headerBytes, cancellationToken).ConfigureAwait(false);

                    var files = new List<ManifestFile>(entries.Count);
                    long totalLength = 0;
                    var totalChunks = 0;
                    for (var fileIndex = 0; fileIndex < entries.Count; fileIndex++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var source = entries[fileIndex];
                        var writer = new ChunkingWriteStream(archive, key, headerHash, source.Name, fileIndex, cancellationToken,
                            length =>
                            {
                                totalLength = checked(totalLength + length);
                                totalChunks = checked(totalChunks + 1);
                                if (totalLength > MaxPlaintextLength || totalChunks > MaxChunks) throw new InvalidDataException("Archive limits exceeded.");
                            },
                            (length, hash, chunks) => files.Add(new ManifestFile(source.Name, length, hash, chunks)));
                        try
                        {
                            await source.WriteAsync(writer, cancellationToken).ConfigureAwait(false);
                            await writer.CompleteAsync().ConfigureAwait(false);
                        }
                        finally { writer.Dispose(); }
                    }

                    var manifest = SerializeManifest(files);
                    try
                    {
                        if (manifest.Length > MaxManifestLength) throw new InvalidDataException("Archive manifest exceeds its limit.");
                        var encryptedManifest = AuthenticatedEnvelope.Encrypt(manifest, key.Span, CreateManifestContext(headerHash));
                        try { await WriteEntryAsync(archive, ManifestEntryName, encryptedManifest, cancellationToken).ConfigureAwait(false); }
                        finally { CryptographicOperations.ZeroMemory(encryptedManifest); }
                    }
                    finally { CryptographicOperations.ZeroMemory(manifest); }
                }
                destination.Position = 0;
            }
            catch
            {
                ClearDestination(destination);
                throw;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerBytes);
            CryptographicOperations.ZeroMemory(headerHash);
        }
    }

    internal static string BackupVerification(Stream source, Guid datasetId, ReadOnlySpan<byte> key, CancellationToken token)
    {
        ValidateSource(source);
        ValidateDirectory(source, token);
        source.Position = 0;
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        var headerBytes = ReadEntry(GetSingleEntry(archive, HeaderEntryName), MaxHeaderLength);
        var encrypted = ReadEntry(GetSingleEntry(archive, ManifestEntryName), AuthenticatedEnvelope.EnvelopeLengthForPlaintext(MaxManifestLength));
        byte[] manifest = [];
        try
        {
            var header = ParseHeader(headerBytes);
            if (header.Kind != ArchiveKind.Backup || header.DatasetId != datasetId) throw new InvalidDataException("Unexpected backup archive.");
            var headerHash = SHA256.HashData(SerializeHeader(header));
            manifest = AuthenticatedEnvelope.Decrypt(encrypted, key, CreateManifestContext(headerHash));
            return JsonSerializer.Serialize(new
            {
                header.ArchiveId,
                source.Length,
                ManifestSha256 = Convert.ToHexString(SHA256.HashData(manifest)),
                HeaderBinding = Convert.ToHexString(SHA256.HashData(encrypted))
            });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerBytes);
            CryptographicOperations.ZeroMemory(encrypted);
            CryptographicOperations.ZeroMemory(manifest);
        }
    }

    public static async Task<ArchiveHeader> ReadHeaderAsync(Stream source, CancellationToken cancellationToken = default)
    {
        ValidateSource(source);
        ValidateDirectory(source, cancellationToken);
        source.Position = 0;
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        return await ReadHeaderAsync(archive, cancellationToken).ConfigureAwait(false);
    }

    public static async Task ReadAsync(Stream source, ArchiveHeader expectedHeader, ReadOnlyMemory<byte> key,
        Func<string, Stream, CancellationToken, Task> consume, CancellationToken cancellationToken = default)
    {
        ValidateSource(source);
        ValidateHeader(expectedHeader);
        ValidateKey(key);
        ArgumentNullException.ThrowIfNull(consume);

        ValidateDirectory(source, cancellationToken);
        source.Position = 0;
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        var actualHeader = await ReadHeaderAsync(archive, cancellationToken).ConfigureAwait(false);
        if (!HeadersEqual(actualHeader, expectedHeader)) throw new InvalidDataException("Archive header does not match the expected header.");

        var headerBytes = SerializeHeader(actualHeader);
        var headerHash = SHA256.HashData(headerBytes);
        try
        {
            var manifestEntry = GetSingleEntry(archive, ManifestEntryName);
            var encryptedManifest = await ReadEntryAsync(manifestEntry, AuthenticatedEnvelope.EnvelopeLengthForPlaintext(MaxManifestLength), cancellationToken).ConfigureAwait(false);
            byte[] manifest = [];
            try
            {
                manifest = AuthenticatedEnvelope.Decrypt(encryptedManifest, key.Span, CreateManifestContext(headerHash));
                var files = ParseManifest(manifest);
                ValidateArchiveEntries(archive, files);

                for (var fileIndex = 0; fileIndex < files.Count; fileIndex++)
                {
                    var file = files[fileIndex];
                    using var validating = new FileReadStream(archive, key, headerHash, file, fileIndex);
                    await consume(file.Name, validating, cancellationToken).ConfigureAwait(false);
                    await validating.DrainAsync(cancellationToken).ConfigureAwait(false);
                    validating.Validate();
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encryptedManifest);
                CryptographicOperations.ZeroMemory(manifest);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(headerBytes);
            CryptographicOperations.ZeroMemory(headerHash);
        }
    }

    private static async Task<ArchiveHeader> ReadHeaderAsync(ZipArchive archive, CancellationToken cancellationToken)
    {
        var entry = GetSingleEntry(archive, HeaderEntryName);
        var bytes = await ReadEntryAsync(entry, MaxHeaderLength, cancellationToken).ConfigureAwait(false);
        try { return ParseHeader(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static async Task WriteEntryAsync(ZipArchive archive, string name, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
        await using var output = entry.Open();
        await output.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, int maximumLength, CancellationToken cancellationToken)
    {
        if (entry.Length < 0 || entry.Length > maximumLength || entry.CompressedLength != entry.Length)
            throw new InvalidDataException("Archive entry is invalid or compressed.");

        var bytes = GC.AllocateUninitializedArray<byte>((int)entry.Length);
        try
        {
            await using var input = entry.Open();
            await input.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            return bytes;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw;
        }
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int maximumLength)
    {
        if (entry.Length < 0 || entry.Length > maximumLength || entry.CompressedLength != entry.Length)
            throw new InvalidDataException("Archive entry is invalid or compressed.");

        var bytes = GC.AllocateUninitializedArray<byte>((int)entry.Length);
        try
        {
            using var input = entry.Open();
            input.ReadExactly(bytes);
            return bytes;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw;
        }
    }

    private static void ValidateArchiveEntries(ZipArchive archive, IReadOnlyList<ManifestFile> files)
    {
        var expected = new HashSet<string>(StringComparer.Ordinal) { HeaderEntryName, ManifestEntryName };
        var chunks = 0;
        for (var fileIndex = 0; fileIndex < files.Count; fileIndex++)
            for (var chunkIndex = 0; chunkIndex < files[fileIndex].Chunks; chunkIndex++)
            {
                if (++chunks > MaxChunks || !expected.Add(ChunkEntryName(fileIndex, chunkIndex))) throw new InvalidDataException("Invalid archive entries.");
            }

        if (archive.Entries.Count != expected.Count) throw new InvalidDataException("Archive has missing or extra entries.");
        var actual = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (IsLink(entry) || !actual.Add(entry.FullName) || !expected.Contains(entry.FullName))
                throw new InvalidDataException("Archive has invalid entries.");
        }
    }

    private static ZipArchiveEntry GetSingleEntry(ZipArchive archive, string name)
    {
        ZipArchiveEntry? found = null;
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName != name) continue;
            if (found is not null || IsLink(entry)) throw new InvalidDataException("Archive has duplicate or invalid entries.");
            found = entry;
        }
        return found ?? throw new InvalidDataException("Archive entry is missing.");
    }

    private static bool IsLink(ZipArchiveEntry entry) => ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000;

    private static byte[] SerializeHeader(ArchiveHeader header)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", header.FormatVersion);
            writer.WriteNumber("kind", (int)header.Kind);
            writer.WriteString("archiveId", header.ArchiveId);
            writer.WriteString("datasetId", header.DatasetId);
            writer.WriteString("keyId", header.KeyId);
            writer.WriteString("cryptoProfile", header.CryptoProfile);
            writer.WriteBase64String("wrappedKeyMaterial", header.WrappedKeyMaterial);
            writer.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    private static ArchiveHeader ParseHeader(byte[] bytes)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            RequireObject(root, "formatVersion", "kind", "archiveId", "datasetId", "keyId", "cryptoProfile", "wrappedKeyMaterial");
            var header = new ArchiveHeader(
                root.GetProperty("formatVersion").GetInt32(),
                (ArchiveKind)root.GetProperty("kind").GetInt32(),
                root.GetProperty("archiveId").GetGuid(),
                root.GetProperty("datasetId").GetGuid(),
                root.GetProperty("keyId").GetGuid(),
                root.GetProperty("cryptoProfile").GetString() ?? string.Empty,
                root.GetProperty("wrappedKeyMaterial").GetBytesFromBase64());
            ValidateHeader(header);
            return header;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("Invalid archive header.", exception);
        }
    }

    private static byte[] SerializeManifest(IReadOnlyList<ManifestFile> files)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", FormatVersion);
            writer.WritePropertyName("files");
            writer.WriteStartArray();
            foreach (var file in files)
            {
                writer.WriteStartObject();
                writer.WriteString("name", file.Name);
                writer.WriteNumber("length", file.Length);
                writer.WriteString("sha256", Convert.ToHexString(file.Hash));
                writer.WriteNumber("chunks", file.Chunks);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    private static List<ManifestFile> ParseManifest(byte[] bytes)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            RequireObject(root, "formatVersion", "files");
            if (root.GetProperty("formatVersion").GetInt32() != FormatVersion || root.GetProperty("files").ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Invalid archive manifest.");

            var files = new List<ManifestFile>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            long totalLength = 0;
            var totalChunks = 0;
            foreach (var item in root.GetProperty("files").EnumerateArray())
            {
                RequireObject(item, "name", "length", "sha256", "chunks");
                var name = item.GetProperty("name").GetString() ?? string.Empty;
                var length = item.GetProperty("length").GetInt64();
                var chunks = item.GetProperty("chunks").GetInt32();
                var hash = Convert.FromHexString(item.GetProperty("sha256").GetString() ?? string.Empty);
                ValidateLogicalName(name);
                if (!names.Add(name) || length < 0 || hash.Length != 32 || chunks != ExpectedChunks(length))
                    throw new InvalidDataException("Invalid archive manifest.");
                if (files.Count == MaxFiles) throw new InvalidDataException("Archive limits exceeded.");
                totalLength = checked(totalLength + length);
                totalChunks = checked(totalChunks + chunks);
                if (totalLength > MaxPlaintextLength || totalChunks > MaxChunks) throw new InvalidDataException("Archive limits exceeded.");
                files.Add(new ManifestFile(name, length, hash, chunks));
            }
            return files;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException or ArgumentOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("Invalid archive manifest.", exception);
        }
    }

    private static void RequireObject(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid archive JSON.");
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
            if (!found.Add(property.Name) || !names.Contains(property.Name, StringComparer.Ordinal)) throw new InvalidDataException("Invalid archive JSON.");
        if (found.Count != names.Length) throw new InvalidDataException("Invalid archive JSON.");
    }

    private static int ExpectedChunks(long length) => checked((int)Math.Max(1, (length + ChunkLength - 1) / ChunkLength));

    private static string ChunkEntryName(int fileIndex, int chunkIndex) => $"chunks/{fileIndex:D8}/{chunkIndex:D8}.aead";

    private static byte[] CreateManifestContext(ReadOnlySpan<byte> headerHash) => CreateContext(headerHash, string.Empty, -1, -1, ManifestContextSuffix);

    private static byte[] CreateChunkContext(ReadOnlySpan<byte> headerHash, string name, int fileIndex, int chunkIndex) =>
        CreateContext(headerHash, name, fileIndex, chunkIndex, ReadOnlySpan<byte>.Empty);

    private static byte[] CreateContext(ReadOnlySpan<byte> headerHash, string name, int fileIndex, int chunkIndex, ReadOnlySpan<byte> suffix)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        try
        {
            var context = new byte[Encoding.ASCII.GetByteCount("Danka.NET/archive/v1/") + headerHash.Length + nameBytes.Length + suffix.Length + 32];
            var written = Encoding.ASCII.GetBytes("Danka.NET/archive/v1/", context);
            headerHash.CopyTo(context.AsSpan(written));
            written += headerHash.Length;
            nameBytes.CopyTo(context.AsSpan(written));
            written += nameBytes.Length;
            written += Encoding.ASCII.GetBytes($"/{fileIndex}/{chunkIndex}", context.AsSpan(written));
            suffix.CopyTo(context.AsSpan(written));
            return context.AsSpan(0, written + suffix.Length).ToArray();
        }
        finally { CryptographicOperations.ZeroMemory(nameBytes); }
    }

    private static bool HeadersEqual(ArchiveHeader left, ArchiveHeader right) =>
        left.FormatVersion == right.FormatVersion && left.Kind == right.Kind && left.ArchiveId == right.ArchiveId &&
        left.DatasetId == right.DatasetId && left.KeyId == right.KeyId && left.CryptoProfile == right.CryptoProfile &&
        CryptographicOperations.FixedTimeEquals(left.WrappedKeyMaterial, right.WrappedKeyMaterial);

    private static void ValidateHeader(ArchiveHeader? header)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (header.FormatVersion != FormatVersion || !Enum.IsDefined(header.Kind) || header.ArchiveId == Guid.Empty ||
            header.DatasetId == Guid.Empty || header.KeyId == Guid.Empty || header.CryptoProfile != Profile ||
            header.WrappedKeyMaterial is null || header.WrappedKeyMaterial.Length != ExpectedWrappedKeyMaterialLength(header.Kind))
            throw new InvalidDataException("Invalid archive header.");
        if (SerializeHeader(header).Length > MaxHeaderLength) throw new InvalidDataException("Archive header exceeds its limit.");
    }

    private static int ExpectedWrappedKeyMaterialLength(ArchiveKind kind) =>
        AuthenticatedEnvelope.EnvelopeLengthForPlaintext(kind == ArchiveKind.Backup ? 96 : 32);

    private static void ValidateLogicalName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 128 || name[0] == '/' || name[^1] == '/') throw new InvalidDataException("Invalid archive logical name.");
        foreach (var segment in name.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..") throw new InvalidDataException("Invalid archive logical name.");
            foreach (var character in segment)
                if (!(character is >= 'a' and <= 'z' or >= '0' and <= '9' or '/' or '.' or '_' or '-'))
                    throw new InvalidDataException("Invalid archive logical name.");
        }
    }

    private static void ValidateKey(ReadOnlyMemory<byte> key)
    {
        if (key.Length != 32) throw new ArgumentException("A 256-bit key is required.", nameof(key));
    }

    private static void ValidateDestination(Stream? destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanSeek || !destination.CanWrite) throw new ArgumentException("A seekable writable stream is required.", nameof(destination));
    }

    private static void ValidateSource(Stream? source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanSeek || !source.CanRead) throw new ArgumentException("A seekable readable stream is required.", nameof(source));
    }

    private static void ClearDestination(Stream destination)
    {
        try { destination.Position = 0; destination.SetLength(0); }
        catch { }
    }

    private sealed record ManifestFile(string Name, long Length, byte[] Hash, int Chunks);

    private sealed class ChunkingWriteStream : Stream
    {
        private readonly ZipArchive _archive;
        private readonly ReadOnlyMemory<byte> _key;
        private readonly byte[] _headerHash;
        private readonly string _name;
        private readonly int _fileIndex;
        private readonly CancellationToken _cancellationToken;
        private readonly Action<int> _reserveChunk;
        private readonly Action<long, byte[], int> _complete;
        private readonly byte[] _buffer = GC.AllocateUninitializedArray<byte>(ChunkLength);
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private int _buffered;
        private int _chunks;
        private long _length;
        private bool _completed;

        public ChunkingWriteStream(ZipArchive archive, ReadOnlyMemory<byte> key, byte[] headerHash, string name, int fileIndex,
            CancellationToken cancellationToken, Action<int> reserveChunk, Action<long, byte[], int> complete)
        {
            _archive = archive;
            _key = key;
            _headerHash = headerHash;
            _name = name;
            _fileIndex = fileIndex;
            _cancellationToken = cancellationToken;
            _reserveChunk = reserveChunk;
            _complete = complete;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !_completed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureOpen();
            while (!buffer.IsEmpty)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var copied = Math.Min(ChunkLength - _buffered, buffer.Length);
                buffer[..copied].CopyTo(_buffer.AsSpan(_buffered));
                _hash.AppendData(buffer[..copied]);
                _buffered += copied;
                _length = checked(_length + copied);
                buffer = buffer[copied..];
                if (_buffered == ChunkLength) FlushChunk();
            }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            EnsureOpen();
            while (!buffer.IsEmpty)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                cancellationToken.ThrowIfCancellationRequested();
                var copied = Math.Min(ChunkLength - _buffered, buffer.Length);
                buffer[..copied].CopyTo(_buffer.AsMemory(_buffered));
                _hash.AppendData(buffer.Span[..copied]);
                _buffered += copied;
                _length = checked(_length + copied);
                buffer = buffer[copied..];
                if (_buffered == ChunkLength) await FlushChunkAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        public async ValueTask CompleteAsync()
        {
            if (_completed) return;
            await FlushChunkAsync(_cancellationToken, writeEmpty: _chunks == 0).ConfigureAwait(false);
            _completed = true;
            _complete(_length, _hash.GetHashAndReset(), _chunks);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hash.Dispose();
                CryptographicOperations.ZeroMemory(_buffer);
            }
            base.Dispose(disposing);
        }

        private void FlushChunk() => FlushChunkCoreAsync(_cancellationToken, false, false).GetAwaiter().GetResult();
        private ValueTask FlushChunkAsync(CancellationToken cancellationToken, bool writeEmpty = false) => FlushChunkCoreAsync(cancellationToken, writeEmpty, true);

        private async ValueTask FlushChunkCoreAsync(CancellationToken cancellationToken, bool writeEmpty, bool asynchronous)
        {
            EnsureOpen();
            if (_buffered == 0 && !writeEmpty) return;
            cancellationToken.ThrowIfCancellationRequested();
            _reserveChunk(_buffered);
            if (++_chunks > MaxChunks) throw new InvalidDataException("Archive limits exceeded.");
            var encrypted = AuthenticatedEnvelope.Encrypt(_buffer.AsSpan(0, _buffered), _key.Span,
                CreateChunkContext(_headerHash, _name, _fileIndex, _chunks - 1));
            try
            {
                var entry = _archive.CreateEntry(ChunkEntryName(_fileIndex, _chunks - 1), CompressionLevel.NoCompression);
                await using var output = entry.Open();
                if (asynchronous) await output.WriteAsync(encrypted, cancellationToken).ConfigureAwait(false);
                else output.Write(encrypted);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encrypted);
                CryptographicOperations.ZeroMemory(_buffer.AsSpan(0, _buffered));
                _buffered = 0;
            }
        }

        private void EnsureOpen()
        {
            if (_completed) throw new ObjectDisposedException(nameof(ChunkingWriteStream));
        }
    }

    private sealed class FileReadStream : Stream
    {
        private readonly ZipArchive _archive;
        private readonly ReadOnlyMemory<byte> _key;
        private readonly byte[] _headerHash;
        private readonly ManifestFile _file;
        private readonly int _fileIndex;
        private readonly IncrementalHash _hash;
        private byte[]? _plaintext;
        private int _offset;
        private int _chunkIndex;
        private long _length;

        public FileReadStream(ZipArchive archive, ReadOnlyMemory<byte> key, byte[] headerHash, ManifestFile file, int fileIndex)
        {
            _archive = archive;
            _key = key;
            _headerHash = headerHash;
            _file = file;
            _fileIndex = fileIndex;
            _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty || !EnsureChunk()) return 0;
            var read = Math.Min(buffer.Length, _plaintext!.Length - _offset);
            _plaintext.AsSpan(_offset, read).CopyTo(buffer);
            _offset += read;
            Append(buffer[..read]);
            return read;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty || !await EnsureChunkAsync(cancellationToken).ConfigureAwait(false)) return 0;
            var read = Math.Min(buffer.Length, _plaintext!.Length - _offset);
            _plaintext.AsMemory(_offset, read).CopyTo(buffer);
            _offset += read;
            Append(buffer.Span[..read]);
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public async Task DrainAsync(CancellationToken cancellationToken)
        {
            var buffer = new byte[64 * 1024];
            try
            {
                while (await ReadAsync(buffer, cancellationToken).ConfigureAwait(false) != 0) { }
            }
            finally { CryptographicOperations.ZeroMemory(buffer); }
        }

        public void Validate()
        {
            if (_length != _file.Length || _chunkIndex != _file.Chunks || !CryptographicOperations.FixedTimeEquals(_hash.GetHashAndReset(), _file.Hash))
                throw new InvalidDataException("Archive file integrity check failed.");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hash.Dispose();
                if (_plaintext is not null) CryptographicOperations.ZeroMemory(_plaintext);
            }
            base.Dispose(disposing);
        }

        private void Append(ReadOnlySpan<byte> bytes)
        {
            _hash.AppendData(bytes);
            _length = checked(_length + bytes.Length);
        }

        private bool EnsureChunk()
        {
            if (_plaintext is not null && _offset < _plaintext.Length) return true;
            if (_plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(_plaintext);
                _plaintext = null;
            }
            if (_chunkIndex == _file.Chunks) return false;
            var expectedLength = ExpectedChunkLength();
            var encrypted = ReadEntry(GetSingleEntry(_archive, ChunkEntryName(_fileIndex, _chunkIndex)), AuthenticatedEnvelope.EnvelopeLengthForPlaintext(expectedLength));
            try
            {
                _plaintext = AuthenticatedEnvelope.Decrypt(encrypted, _key.Span, CreateChunkContext(_headerHash, _file.Name, _fileIndex, _chunkIndex));
                if (_plaintext.Length != expectedLength) throw new InvalidDataException("Invalid archive chunk length.");
                _offset = 0;
                _chunkIndex++;
                return true;
            }
            finally { CryptographicOperations.ZeroMemory(encrypted); }
        }

        private async ValueTask<bool> EnsureChunkAsync(CancellationToken cancellationToken)
        {
            if (_plaintext is not null && _offset < _plaintext.Length) return true;
            if (_plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(_plaintext);
                _plaintext = null;
            }
            if (_chunkIndex == _file.Chunks) return false;
            var expectedLength = ExpectedChunkLength();
            var encrypted = await ReadEntryAsync(GetSingleEntry(_archive, ChunkEntryName(_fileIndex, _chunkIndex)), AuthenticatedEnvelope.EnvelopeLengthForPlaintext(expectedLength), cancellationToken).ConfigureAwait(false);
            try
            {
                _plaintext = AuthenticatedEnvelope.Decrypt(encrypted, _key.Span, CreateChunkContext(_headerHash, _file.Name, _fileIndex, _chunkIndex));
                if (_plaintext.Length != expectedLength) throw new InvalidDataException("Invalid archive chunk length.");
                _offset = 0;
                _chunkIndex++;
                return true;
            }
            finally { CryptographicOperations.ZeroMemory(encrypted); }
        }

        private int ExpectedChunkLength() => (int)Math.Min(ChunkLength, _file.Length - (long)_chunkIndex * ChunkLength);
    }
}
