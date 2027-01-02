using Danka.NET.Application.Common;

namespace Danka.NET.UI.WinUI;

internal enum AutoSaveState { Clean, Pending, PausedIme, Saving, WaitingValid, Failed }

internal sealed class AutoSaveCoordinator : IDisposable
{
    private readonly Func<object?> target;
    private readonly Func<bool> dirty;
    private readonly Func<Func<Guid, CancellationToken, Task<Action>>?> capture;
    private readonly Action changed;
    private readonly ImeCompositionTracker ime;
    private readonly CancellationToken lifetime;
    private readonly Func<Exception, bool> transient;
    private readonly TimeProvider clock;
    private object? selected;
    private CancellationTokenSource? selection;
    private CancellationTokenSource? timer;
    private Task<bool>? flight;
    private long version;
    private Guid operation;
    private bool disposed;
    public AutoSaveState State { get; private set; }
    public Exception? Error { get; private set; }
    public bool Saving => flight is { IsCompleted: false };

    public AutoSaveCoordinator(Func<object?> target, Func<bool> dirty,
        Func<Func<Guid, CancellationToken, Task<Action>>?> capture, Action changed,
        ImeCompositionTracker ime, CancellationToken lifetime, Func<Exception, bool> transient, TimeProvider? clock = null)
    {
        this.target = target;
        this.dirty = dirty;
        this.capture = capture;
        this.changed = changed;
        this.ime = ime;
        this.lifetime = lifetime;
        this.transient = transient;
        this.clock = clock ?? TimeProvider.System;
        ime.Changed += CompositionChanged;
        ime.FocusLost += FocusLost;
    }

    public void NotifyDraftChanged()
    {
        if (!TrackTarget()) return;
        version++;
        operation = Guid.Empty;
        if (!Saving) Schedule();
    }

    private bool TrackTarget()
    {
        if (disposed || lifetime.IsCancellationRequested) return false;
        var current = target();
        if (!Equals(current, selected))
        {
            Reset();
            selected = current;
        }
        if (current is null) return false;
        selection ??= CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        return true;
    }

    private bool Owns(CancellationToken token) =>
        !token.IsCancellationRequested && !disposed && selected is not null && Equals(selected, target());

    private void CompositionChanged()
    {
        if (State is (AutoSaveState.Pending or AutoSaveState.PausedIme) && selection is not null && Owns(selection.Token))
            Schedule(800);
    }

    private void FocusLost()
    {
        if (State is (AutoSaveState.Pending or AutoSaveState.Saving) && selection is not null && Owns(selection.Token))
            _ = FlushAsync(version);
    }

    private void Schedule(int milliseconds = 1500)
    {
        CancelTimer();
        if (!dirty()) Set(AutoSaveState.Clean);
        else if (ime.IsComposing) Set(AutoSaveState.PausedIme);
        else
        {
            timer = CancellationTokenSource.CreateLinkedTokenSource(selection!.Token);
            _ = DelayAsync(milliseconds, timer);
            Set(AutoSaveState.Pending);
        }
    }

    private async Task DelayAsync(int milliseconds, CancellationTokenSource delay)
    {
        using (delay)
        {
            try { await Task.Delay(TimeSpan.FromMilliseconds(milliseconds), clock, delay.Token); }
            catch (OperationCanceledException) when (delay.IsCancellationRequested) { return; }
            finally { if (timer == delay) timer = null; }
            if (!Owns(delay.Token)) return;
            await SaveOnceAsync(selection!.Token);
        }
    }

    private void CancelTimer()
    {
        var delay = timer;
        timer = null;
        delay?.Cancel();
    }

    public Task<bool> FlushAsync() => FlushAsync(null);

    private async Task<bool> FlushAsync(long? focusVersion)
    {
        if (!TrackTarget()) return false;
        var token = selection!.Token;
        while (Owns(token) && (!focusVersion.HasValue || version == focusVersion))
        {
            CancelTimer();
            if (!Saving && !dirty())
            {
                Set(AutoSaveState.Clean);
                return true;
            }
            if (!await SaveOnceAsync(token)) return false;
        }
        return false;
    }

    private Task<bool> SaveOnceAsync(CancellationToken token)
    {
        if (Saving) return flight!;
        if (ime.IsComposing)
        {
            Set(AutoSaveState.PausedIme);
            return Task.FromResult(false);
        }
        return flight = SaveAsync(token);
    }

    private async Task<bool> SaveAsync(CancellationToken token)
    {
        var submitted = version;
        try
        {
            var send = capture();
            if (send is null)
            {
                Set(AutoSaveState.WaitingValid);
                return false;
            }
            if (operation == Guid.Empty) operation = Guid.NewGuid();
            var id = operation;
            Set(AutoSaveState.Saving);
            Action apply;
            try { apply = await send(id, token); }
            catch (Exception ex) when (transient(ex))
            {
                if (!Owns(token)) return false;
                if (ime.IsComposing)
                {
                    Schedule();
                    return false;
                }
                apply = await send(id, token);
            }
            if (!Owns(token)) return false;
            apply();
            if (!Owns(token)) return false;
            operation = Guid.Empty;
            if (dirty() && version == submitted)
            {
                Set(AutoSaveState.Failed, new UseCaseException("AUTOSAVE_CHANGED", "入力内容を確認して再度お試しください。"));
                return false;
            }
            Schedule();
            return true;
        }
        catch (Exception ex)
        {
            if (!Owns(token)) return false;
            if (ex is ZenValidation.ValidationException or UseCaseException { Code: "VALIDATION_FAILED" or "INPUT_INCOMPLETE" or "DATE_INVALID" or "DATE_REQUIRED" })
            {
                if (version != submitted) Schedule();
                else Set(AutoSaveState.WaitingValid);
            }
            else Set(AutoSaveState.Failed, ex);
            return false;
        }
    }

    private void Set(AutoSaveState next, Exception? error = null)
    {
        if (State == next && Error == error) return;
        State = next;
        Error = error;
        changed();
    }

    public void Reset()
    {
        selected = null;
        CancelTimer();
        selection?.Cancel();
        selection?.Dispose();
        selection = null;
        flight = null;
        operation = Guid.Empty;
        State = AutoSaveState.Clean;
        Error = null;
    }

    public void Dispose()
    {
        disposed = true;
        ime.Changed -= CompositionChanged;
        ime.FocusLost -= FocusLost;
        Reset();
    }
}
