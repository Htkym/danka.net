using Danka.NET.Application.Storage;
using Danka.NET.Infrastructure.Storage;

namespace Danka.NET.Infrastructure.Tests.Storage;

internal sealed class AfterStageStore(Func<Task> action) : IOutputFileStore
{
    public async ValueTask<IStagedOutputFile> StageAsync(string destination, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        var file = await new OutputFileStore().StageAsync(destination, bytes, cancellationToken);
        try { await action(); return file; }
        catch { await file.DisposeAsync(); throw; }
    }
}
