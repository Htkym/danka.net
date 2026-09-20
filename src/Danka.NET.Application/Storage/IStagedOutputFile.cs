namespace Danka.NET.Application.Storage;

public interface IStagedOutputFile : IAsyncDisposable
{
    /// <summary>Short synchronous rename, called inside the final permission and database consistency boundary.</summary>
    void Complete();
}
