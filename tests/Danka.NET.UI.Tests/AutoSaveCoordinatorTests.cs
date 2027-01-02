using Danka.NET.Application.Common;
using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class AutoSaveCoordinatorTests
{
    [Fact]
    public async Task EditsDebounceAndWaitForEveryComposingField()
    {
        var ime = new ImeCompositionTracker();
        var clock = new ManualClock();
        var first = new object();
        var second = new object();
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dirty = true;
        int writes = 0;
        using var coordinator = new AutoSaveCoordinator(() => 1, () => dirty,
            () => (_, _) =>
            {
                writes++;
                return Task.FromResult<Action>(() => dirty = false);
            }, () => { if (!dirty) saved.TrySetResult(); }, ime, default, _ => false, clock);

        coordinator.NotifyDraftChanged();
        var firstDelay = clock.Due;
        Assert.Equal(TimeSpan.FromMilliseconds(1500), firstDelay.Delay);
        coordinator.NotifyDraftChanged();
        Assert.True(firstDelay.Disposed);
        ime.Start(first);
        ime.Start(second);
        Assert.True(clock.Due.Disposed);
        Assert.Equal(AutoSaveState.PausedIme, coordinator.State);
        ime.End(first);
        ime.Leave(first);
        Assert.False(await coordinator.FlushAsync());
        Assert.Equal(0, writes);
        ime.End(second);
        Assert.Equal(TimeSpan.FromMilliseconds(800), clock.Due.Delay);
        clock.Due.Fire();
        await saved.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, writes);
        Assert.Equal(AutoSaveState.Clean, coordinator.State);
    }

    [Theory]
    [InlineData("さらに入力")]
    [InlineData("元の入力")]
    public async Task FlushDrainsConcurrentEditsWithTheRebasedRevision(string next)
    {
        var ime = new ImeCompositionTracker();
        var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<(long, string)>();
        long revision = 7;
        var baseline = "元の入力";
        var text = "保存中";
        using var coordinator = new AutoSaveCoordinator(() => 1, () => text != baseline,
            () =>
            {
                var snapshot = (revision, text);
                return async (_, _) =>
                {
                    requests.Add(snapshot);
                    await response.Task;
                    return () => { baseline = snapshot.text; revision = snapshot.revision + 1; };
                };
            }, () => { }, ime, default, _ => false);
        coordinator.NotifyDraftChanged();
        ime.Leave(new object());
        Assert.Equal(AutoSaveState.Saving, coordinator.State);
        text = next;
        coordinator.NotifyDraftChanged();
        var flush = coordinator.FlushAsync();
        Assert.False(flush.IsCompleted);
        response.SetResult();
        Assert.True(await flush);
        Assert.Equal([(7L, "保存中"), (8L, next)], requests);
        Assert.Equal(next, baseline);
        Assert.Equal(9, revision);
        Assert.Equal(AutoSaveState.Clean, coordinator.State);
    }

    [Fact]
    public async Task TypingInTheNextFieldRestartsDebounceAfterAFocusFlush()
    {
        var response = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ime = new ImeCompositionTracker();
        var clock = new ManualClock();
        var writes = 0;
        var baseline = "";
        var text = "先の欄";
        using var coordinator = new AutoSaveCoordinator(() => 1, () => baseline != text,
            () => (_, _) =>
            {
                writes++;
                return response.Task;
            }, () => { if (baseline.Length != 0) scheduled.TrySetResult(); }, ime, default, _ => false, clock);
        coordinator.NotifyDraftChanged();
        ime.Leave(new object());
        text = "次の欄";
        coordinator.NotifyDraftChanged();
        response.SetResult(() => baseline = "先の欄");
        await scheduled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(AutoSaveState.Pending, coordinator.State);
        Assert.False(clock.Due.Disposed);
        Assert.Equal(1, writes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("DATE_INVALID")]
    [InlineData("DATE_REQUIRED")]
    public async Task IncompleteInputWaitsWithoutSendingAndFocusLossFlushesValidInput(string? error)
    {
        var ime = new ImeCompositionTracker();
        var valid = false;
        var dirty = true;
        using var coordinator = new AutoSaveCoordinator(() => 1, () => dirty,
            () => valid ? (_, _) => Task.FromResult<Action>(() => dirty = false)
                : error is null ? null : throw new UseCaseException(error, "日付を確認してください。"),
            () => { }, ime, default, _ => false);
        coordinator.NotifyDraftChanged();
        Assert.False(await coordinator.FlushAsync());
        Assert.Equal(AutoSaveState.WaitingValid, coordinator.State);
        Assert.Null(coordinator.Error);
        valid = true;
        coordinator.NotifyDraftChanged();
        ime.Leave(new object());
        Assert.False(dirty);
        Assert.Equal(AutoSaveState.Clean, coordinator.State);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task StaleCompletionCannotApplyAfterLockReselectionOrDisposal(int transition)
    {
        using var session = new CancellationTokenSource();
        var response = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = false;
        var target = 1;
        using var coordinator = new AutoSaveCoordinator(() => target, () => !applied,
            () => (_, _) => response.Task, () => { }, new(), session.Token, _ => false);
        coordinator.NotifyDraftChanged();
        var flush = coordinator.FlushAsync();
        switch (transition)
        {
            case 0: session.Cancel(); break;
            case 1: target++; break;
            case 2: coordinator.Reset(); coordinator.NotifyDraftChanged(); break;
            case 3: coordinator.Dispose(); break;
        }
        response.SetResult(() => applied = true);
        Assert.False(await flush);
        Assert.False(applied);
    }

    [Theory]
    [InlineData(1, true, 2)]
    [InlineData(2, false, 2)]
    [InlineData(-1, false, 1)]
    public async Task RetriesOnlyBusyOnlyOnceWithSameOperation(int failures, bool succeeds, int count)
    {
        var attempts = new List<Guid>();
        var dirty = true;
        using var coordinator = new AutoSaveCoordinator(() => 1, () => dirty,
            () => (id, _) =>
            {
                attempts.Add(id);
                if (failures < 0) throw new UseCaseException("CONFLICT", "変更されています。");
                if (attempts.Count <= failures) throw new IOException();
                return Task.FromResult<Action>(() => dirty = false);
            }, () => { }, new(), default, error => error is IOException);
        coordinator.NotifyDraftChanged();
        Assert.Equal(succeeds, await coordinator.FlushAsync());
        Assert.Equal(count, attempts.Count);
        Assert.NotEqual(Guid.Empty, Assert.Single(attempts.Distinct()));
        Assert.Equal(succeeds ? AutoSaveState.Clean : AutoSaveState.Failed, coordinator.State);
    }

    private sealed class ManualClock : TimeProvider
    {
        public Alarm Due { get; private set; } = null!;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            Due = new(callback, state, dueTime);

        public sealed class Alarm(TimerCallback callback, object? state, TimeSpan delay) : ITimer
        {
            public TimeSpan Delay => delay;
            public bool Disposed { get; private set; }
            public void Fire() => callback(state);
            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
