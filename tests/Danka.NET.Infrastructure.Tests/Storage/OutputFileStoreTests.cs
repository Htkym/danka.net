using Danka.NET.Infrastructure.Storage;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class OutputFileStoreTests
{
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
