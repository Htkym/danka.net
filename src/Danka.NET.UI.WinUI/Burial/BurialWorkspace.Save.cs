using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using static Danka.NET.UI.WinUI.BurialForm;

namespace Danka.NET.UI.WinUI;

internal sealed partial class BurialWorkspace
{
    protected override async Task SaveAsync(CancellationToken ct)
    {
        if (InMap)
        {
            await SaveMapAsync(ct);
            return;
        }
        if (draft is not { } form || !CanSave) throw Missing();
        if (!pending && form is Series series)
        {
            _ = series.Numbers.Codes();
            if (!await Runtime.Interaction.ConfirmAsync(series.Action, SeriesConfirmation(series), ct)) return;
        }
        var explanation = form.Revision > 0 ? reason : null;
        if (!pending && form.Consequential &&
            !await Runtime.Interaction.ConfirmAsync(form.Action, Confirmation(form), ct)) return;
        EnsureActive(ct);
        if (form != draft || explanation != (form.Revision > 0 ? reason : null) || !CanSave) throw Missing();
        var operation = Operation((form, explanation));
        var retry = pending;
        pending = true;
        LedgerSaveResult result;
        try
        {
            result = await Send(form.Access, (bus, token) => form switch
            {
                Site s => bus.SendAsync(new SaveBurialSite(operation, s.Id, s.Revision, s.Input, explanation), token),
                Node n => bus.SendAsync(new SaveLocation(operation, n.Id, n.Revision, n.Value, explanation), token),
                Space s => bus.SendAsync(new SaveBurialSpace(operation, s.Id, s.Revision, s.Input, explanation), token),
                Right { Succession: true, PriorId: { } prior } r => bus.SendAsync(new SucceedBurialRight(operation, r.Id,
                    prior, r.Revision, r.Input with { KnownSince = r.Date.ToDate(User.UserId) }, explanation!), token),
                Relinquish r => bus.SendAsync(new RelinquishBurialRight(operation, r.Id, r.PriorId, r.Revision,
                    r.SpaceRevision, r.Date.ToDate(User.UserId) ?? throw Missing(), r.After, explanation!), token),
                Transfer { Target: { } target } move => bus.SendAsync(new TransferInterment(operation, move.Id, move.PriorId,
                    move.Revision, move.Kind, target.Placement(move.Date, User.UserId, move.Note), explanation!), token),
                Series s => bus.SendAsync(s.Command(operation), token),
                Right r => bus.SendAsync(new RecordBurialRight(operation, r.Id,
                    r.Input with { KnownSince = r.Date.ToDate(User.UserId) }, r.PriorId, r.Revision, explanation), token),
                Interment i => bus.SendAsync(new RecordInterment(operation, i.Id,
                    i.Input with { IntermentDate = i.Date.ToDate(User.UserId) }, i.PriorId, i.Revision, explanation), token),
                DeleteSpace d => bus.SendAsync(new SetBurialSpaceDeleted(operation, d.Id, d.Revision, d.Delete, explanation!), token),
                VoidRight r => bus.SendAsync(new VoidBurialRight(operation, r.Id, r.Revision, explanation!), token),
                CancelInterment i => bus.SendAsync(new VoidInterment(operation, i.Id, i.Revision, explanation!), token),
                _ => throw Missing()
            }, ct);
        }
        catch (UseCaseException) when (!retry) { pending = false; throw; }
        EnsureActive(ct);
        if (result.Id != form.Id || form != draft) throw SaveUncertain();
        await ReloadSavedAsync(form, result, ct);
        Status = form switch
        {
            Site => "施設を保存しました。",
            Node => "階層を保存しました。",
            Space => "区画を保存しました。",
            Series s => $"{s.Preview} を登録しました。",
            _ => form.Action + "　完了"
        };
    }

    private async Task ReloadSavedAsync(BurialForm form, LedgerSaveResult saved, CancellationToken ct)
    {
        if (form is Site or Node)
        {
            var site = form is Site ? form.Id : SiteId;
            var next = await ReadCatalogAsync(site, "", Filter.Active, form is Node ? form.Id : null, ct);
            if (form is Site s && (next.Site?.Revision != saved.Revision || next.Site.Input != s.Input) ||
                form is Node n && (next.Tree.Find(n.Id) is not { } node || node.Revision != saved.Revision ||
                    node.NameRaw != n.Input.NameRaw || node.CodeRaw != n.Input.CodeRaw || node.SortOrder != n.Value.SortOrder))
                throw SaveUncertain();
            catalog = next;
            SelectedSpaceId = null;
            CloseForm();
            return;
        }
        if (form is Transfer { Target: { } target } move)
        {
            var source = await GetSpaceAsync(space?.Id ?? throw Missing(), ct);
            var destination = await GetSpaceAsync(target.Id, ct);
            var sourceStatus = move.Kind == EntryKind.Split ? CurrentRecordStatus.Current : CurrentRecordStatus.Historical;
            if (!source.Interments.Any(i => i.Id == move.PriorId && i.Status == sourceStatus) ||
                !destination.Interments.Any(i => i.Id == saved.Id && i.Revision == saved.Revision &&
                    i.PredecessorId == move.PriorId && i.EntryKind == move.Kind && i.Status == CurrentRecordStatus.Current))
                throw SaveUncertain();
            var next = await ReadCatalogAsync(destination.Input.BurialSiteId, "", Filter.Active, null, ct);
            await OpenSpaceAsync(destination, ct, next);
        }
        else if (form is Series series)
        {
            var next = await ReadRowsAsync(catalog with { Search = "", Filter = Filter.Active, Scope = series.Scope }, ct);
            EnsureActive(ct);
            if (series != draft || series.SiteId != SiteId || series.Numbers.Resolve(next.Spaces, series.SiteId, series.Scope)[0] != saved.Id)
                throw SaveUncertain();
            catalog = next;
            lastSeries = series.Numbers;
            lastScope = series.Scope;
            SelectedSpaceId = saved.Id;
            CloseForm();
            return;
        }
        var updated = await ReadRowsAsync(catalog, ct);
        if (form is DeleteSpace)
        {
            if (updated.Spaces.Any(s => s.Id == saved.Id)) throw SaveUncertain();
            catalog = updated;
            SelectedSpaceId = null;
            CloseForm();
            return;
        }
        var selected = form is Space ? saved.Id : space?.Id ?? throw Missing();
        var row = await GetSpaceAsync(selected, ct);
        if (!Confirmed(row, form, saved)) throw SaveUncertain();
        await OpenSpaceAsync(row, ct, updated);
    }

    private static bool Confirmed(BurialSpaceDetails row, BurialForm form, LedgerSaveResult saved)
    {
        var right = row.Rights.SingleOrDefault(r => r.Id == saved.Id && r.Revision == saved.Revision);
        var interment = row.Interments.SingleOrDefault(i => i.Id == saved.Id && i.Revision == saved.Revision);
        return form switch
        {
            Space s => row.Id == saved.Id && row.Revision == saved.Revision && row.Input == s.Input,
            Right { Succession: true } r => right is { Status: CurrentRecordStatus.Current, EntryKind: EntryKind.Succession } &&
                right.PredecessorId == r.PriorId && row.Rights.Any(old => old.Id == r.PriorId && old.Status == CurrentRecordStatus.Historical),
            Relinquish r => right is { Status: CurrentRecordStatus.Historical, EntryKind: EntryKind.Relinquished } &&
                right.PredecessorId == r.PriorId && row.Input.UsageStatus == r.After && row.Rights.All(old => old.Status != CurrentRecordStatus.Current),
            Right r => right is { Status: CurrentRecordStatus.Current } && right.CorrectsRecordId == r.PriorId &&
                (r.PriorId is null || row.Rights.Any(old => old.Id == r.PriorId && old.Status == CurrentRecordStatus.Voided)),
            Interment i => interment is { Status: CurrentRecordStatus.Current } && interment.CorrectsRecordId == i.PriorId &&
                (i.PriorId is null || row.Interments.Any(old => old.Id == i.PriorId && old.Status == CurrentRecordStatus.Voided)),
            VoidRight => right?.Status == CurrentRecordStatus.Voided,
            CancelInterment => interment?.Status == CurrentRecordStatus.Voided,
            _ => false
        };
    }

    private static UseCaseException SaveUncertain() => new("SAVE_STATUS_UNKNOWN", "保存結果を確認できませんでした。同じ入力で保存結果を再確認してください。");
}
