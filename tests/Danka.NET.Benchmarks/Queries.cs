using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Danka.NET.Benchmarks;

internal sealed class Queries : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private readonly IDisposable listeners;
    private IDisposable? commands;
    private readonly HashSet<Guid> connections = [];
    private int selects;

    public Queries() => listeners = DiagnosticListener.AllListeners.Subscribe(this);

    public (int Connections, int Selects) ReadAndReset()
    {
        var snapshot = (connections.Count, selects);
        connections.Clear();
        selects = 0;
        return snapshot;
    }

    public void OnNext(DiagnosticListener listener)
    {
        if (listener.Name == "Microsoft.EntityFrameworkCore")
            commands = listener.Subscribe(this, key => key == RelationalEventId.CommandExecuted.Name);
    }

    public void OnNext(KeyValuePair<string, object?> entry)
    {
        if (entry.Value is not CommandExecutedEventData command) return;
        var sql = command.Command.CommandText.AsSpan().TrimStart();
        if (!sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) && !sql.StartsWith("WITH", StringComparison.OrdinalIgnoreCase)) return;
        connections.Add(command.ConnectionId);
        selects++;
    }

    public void OnError(Exception error) => throw error;
    public void OnCompleted() { }

    public void Dispose()
    {
        listeners.Dispose();
        commands?.Dispose();
    }
}
