using Danka.NET.Application.Storage;
using Microsoft.Data.Sqlite;

namespace Danka.NET.UI.WinUI;

internal abstract partial class WorkspaceComponent
{
    private AutoSaveCoordinator autoSave = null!;
    protected virtual object? AutoSaveTarget => null;
    protected virtual Func<Guid, CancellationToken, Task<Action>>? CaptureAutoSave() => null;
    protected bool AutoSaveActive => Runtime.Preferences.AutoSaveEnabled && AutoSaveTarget is not null;
    protected bool AutoSaving => autoSave.State == AutoSaveState.Saving;

    private AutoSaveCoordinator UseAutoSave() => UseMemo(() =>
        new AutoSaveCoordinator(() => Active && Runtime.Preferences.AutoSaveEnabled && AutoSaveTarget is { } target
                ? (owner.SessionId, target) : null,
            () => Dirty, PrepareAutoSave, RefreshAutoSave, EditingComposition, SessionToken,
            static error => error.GetBaseException() is SqliteException { SqliteErrorCode: 5 or 6 }));

    private Func<Guid, CancellationToken, Task<Action>>? PrepareAutoSave()
    {
        if (!CanSave || HasNewPersonChanges || CaptureAutoSave() is not { } save) return null;
        return async (id, token) =>
        {
            using var scope = AutoSaveScope.Enter();
            return await save(id, token);
        };
    }

    private void RefreshAutoSave()
    {
        if (autoSave.State == AutoSaveState.Clean) Changed();
        else DetailChanged();
    }

    protected void NotifyDraftChanged() => autoSave.NotifyDraftChanged();
    protected void ResetAutoSave() => autoSave.Reset();

    protected Task<bool> FlushAutoSaveAsync() => AutoSaveActive
        ? autoSave.FlushAsync()
        : Task.FromResult(!Dirty && !AutoSaving);

    async Task<bool> IWorkspaceGuard.FlushAutoSaveAsync()
    {
        if (!Active || Busy) return false;
        if (!AutoSaveActive || HasNewPersonChanges) return !AutoSaving;
        if (autoSave.State is AutoSaveState.Failed or AutoSaveState.WaitingValid) return true;
        return await FlushAutoSaveAsync() || Active && autoSave.State is (AutoSaveState.Failed or AutoSaveState.WaitingValid);
    }

    protected Element AutoSaveBar()
    {
        var state = autoSave.State;
        var text = state switch
        {
            AutoSaveState.Clean when !Dirty => "✓ 保存済み",
            AutoSaveState.Saving => "保存しています…",
            AutoSaveState.WaitingValid => "入力中（必須項目が揃うと自動保存されます）",
            AutoSaveState.Failed => $"自動保存できませんでした（{ErrorMessage(autoSave.Error!)}）",
            _ => "変更あり（まもなく自動保存…）"
        };
        return Toolbar(Label(text, 12).AutomationId("AutoSaveStatus").AutomationName(text),
            state is AutoSaveState.Pending or AutoSaveState.PausedIme or AutoSaveState.Failed || state == AutoSaveState.Clean && Dirty
                ? Btn("AutoSaveNow", state == AutoSaveState.Failed ? "再試行" : "今すぐ保存", Save,
                    !EditingComposition.IsComposing).SubtleButton().ToolTip("Ctrl+S")
                : null);
    }
}
