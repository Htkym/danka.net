namespace Danka.NET.Application.Storage;

public interface IStagedOutputFile : IAsyncDisposable
{
    /// <summary>Short synchronous rename, called inside the final permission and database consistency boundary.</summary>
    void Complete();
    /// <summary>Publishes, persists the caller's success record, then accepts the file. A persistence failure leaves the owned file removable on disposal.</summary>
    void Complete(Action persist);
}
