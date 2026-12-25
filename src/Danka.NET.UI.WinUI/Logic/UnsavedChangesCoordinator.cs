namespace Danka.NET.UI.WinUI;

internal interface IWorkspaceGuard
{
    bool Busy { get; }
    bool HasUnsavedInput => false;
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
        try { return await owner.CanLeaveAsync() && ReferenceEquals(Current, owner); }
        finally { pending = false; }
    }
}
