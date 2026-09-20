using Danka.NET.Infrastructure.Storage;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class OutputFileStoreTests
{
    [Fact]
    public async Task StreamingOutputIsReadableBeforePromotionAndFailureRemovesItsTemporaryFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Danka.NET.OutputTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "archive.dankabackup");
            var bytes = new byte[65537]; Random.Shared.NextBytes(bytes);
            var store = new OutputFileStore();
            await using (var staged = await store.StageStreamAsync(path, async (stream, token) =>
            {
                await stream.WriteAsync(bytes, token); stream.Position = 0;
                var copy = new byte[bytes.Length]; await stream.ReadExactlyAsync(copy, token);
                Assert.Equal(bytes, copy); Assert.False(File.Exists(path));
            }, default)) staged.Complete();
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            await Assert.ThrowsAsync<IOException>(() => store.StageStreamAsync(Path.Combine(directory, "failed.dankabackup"), async (stream, token) =>
            {
                await stream.WriteAsync(bytes, token); throw new IOException("fixture verification failure");
            }, default).AsTask());
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory)));
        }
        finally { Directory.Delete(directory, true); } // Fixture owns this unique directory.
    }

    [Fact]
    public async Task StagedHandleRejectsReadersThatWouldPreventCleanup()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Danka.NET.OutputTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var file = await new OutputFileStore().StageAsync(Path.Combine(directory, "guide.pdf"), new byte[] { 1, 2, 3 }, default);
            var temporary = Assert.Single(Directory.GetFiles(directory));
            try
            {
                Assert.Throws<IOException>(() => new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                using (var reader = new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    await file.DisposeAsync(); // Deletion is permitted while this reader is still open.
                Assert.Empty(Directory.GetFiles(directory));
            }
            finally { await file.DisposeAsync(); }
        }
        finally { Directory.Delete(directory, true); } // Fixture owns this unique directory.
    }
}
