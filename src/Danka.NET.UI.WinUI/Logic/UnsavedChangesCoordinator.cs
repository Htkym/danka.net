namespace Danka.NET.UI.WinUI;

internal interface IWorkspaceGuard
{
    bool Busy { get; }
    bool HasUnsavedInput => false;
    Task<bool> FlushAutoSaveAsync() => Task.FromResult(true);
    Task<bool> CanLeaveAsync();
    void Save();
    void Escape();
}

internal sealed class UnsavedChangesCoordinator
{
    public IWorkspaceGuard? Current { get; set; }
    private bool pending;

    public async Task<bool> CanLockAsync(Func<Task<bool>> confirmDiscard)
    {
        if (Current is not { Busy: true } owner) return await CanLeaveAsync();
        if (!owner.HasUnsavedInput) return true;
        return await confirmDiscard() && ReferenceEquals(Current, owner);
    }

    public async Task<bool> CanLeaveAsync()
    {
        var owner = Current;
        if (pending || owner?.Busy == true) return false;
        if (owner is null) return true;
        pending = true;
        try
        {
            if (!await owner.FlushAutoSaveAsync() || !ReferenceEquals(Current, owner) || owner.Busy) return false;
            return await owner.CanLeaveAsync() && ReferenceEquals(Current, owner) && !owner.HasUnsavedInput;
        }
        finally { pending = false; }
    }
}
