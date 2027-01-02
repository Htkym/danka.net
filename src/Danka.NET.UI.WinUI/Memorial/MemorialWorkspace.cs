using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace : WorkspaceComponent
{
    private enum Section { Register, Candidates, Tables, Rules }
    private enum Pending { Edit, Delete, Restore }
    private abstract record Draft(Guid Id, long Revision);
    private Section section;
    private Draft? current, original;
    private Pending pending;
    private IReadOnlyList<MemorialRuleDetails> rules = [];

    protected override bool Dirty => section == Section.Tables ? TableDirty :
        pending != Pending.Edit || current is RegisterDraft { Revision: 0 } || current != original || initialPersonName is not null || HasNewPersonChanges;
    protected override bool CanSave => section == Section.Tables ? CanSaveTable :
        Dirty && initialPersonName is null && !HasNewPersonChanges && (pending switch
        {
            Pending.Delete or Pending.Restore => Allowed(Permission.DeleteOrRestore),
            _ => Allowed(Permission.EditLedger) && current switch
            {
                RegisterDraft register => !register.Details.IsDeleted && register.Ready && CanSaveName(register),
                RuleDraft rule => rule.Numbers.Count != 0 && rule.OtherNumber.Length == 0 && rule.Policy.IsValid,
                _ => false
            }
        });

    protected override object? AutoSaveTarget => section == Section.Tables ? TableAutoSaveTarget :
        pending == Pending.Edit && Allowed(Permission.EditLedger) && current is { Revision: > 0 } draft &&
        (draft is not RegisterDraft entry || !entry.Details.IsDeleted && (AutoSaving || !entry.ManualNameChange && !RemovesRelation(entry)))
            ? (draft.GetType(), draft.Id) : null;

    private bool RemovesRelation(RegisterDraft draft) => original is RegisterDraft saved &&
        (saved.Details.Households.Any(old => draft.Details.Households.All(link => link.Id != old.Id)) ||
         saved.Details.RelatedPeople.Any(old => draft.Details.RelatedPeople.All(link => link.Id != old.Id)));

    protected override Func<Guid, CancellationToken, Task<Action>>? CaptureAutoSave()
    {
        if (section == Section.Tables) return CaptureTableAutoSave();
        if (current is RuleDraft rule) return CaptureRuleSave(rule);
        if (current is not RegisterDraft register || register.ManualNameChange || RemovesRelation(register)) return null;
        var request = DeceasedCommand(register, Guid.Empty);
        DeceasedService.ValidateSave(request);
        return async (id, ct) =>
        {
            var result = await Send(Permission.EditLedger, (bus, token) => bus.SendAsync(request with { OperationId = id }, token), ct);
            return () => ApplyRegisterSave(register, request.Input, result.Revision);
        };
    }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        if (WorkspaceArea == Area.Tables)
        {
            section = Section.Tables;
            EditingComposition.Changed += OnTableComposition;
            var year = Runtime.TakeTableYear();
            await ReadRulesAsync(ct);
            await ReadTablesAsync(year, ct);
            return;
        }
        var id = Runtime.TakeTarget(Area.Memorial, out var registerDeath);
        records = await ReadDeceasedAsync(search, trash, ct);
        if (id is null) return;
        if (registerDeath) await SelectSubjectAsync(id.Value, ct);
        else await OpenDeceasedAsync(id.Value, ct);
    }

    protected override Element View()
    {
        if (WorkspaceArea == Area.Tables) return Tables();
        var main = section switch
        {
            Section.Register => Split(Register(), current is null ? null : Editor),
            Section.Candidates => Split(Candidates(), current is null ? null : Editor),
            Section.Tables => Tables(),
            _ => Rules()
        };
        return Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
            Switcher("MemorialSections", ["過去帳", MemorialText.ListTitle, "表作成", "年忌・忌日の設定"], (int)section, i => SelectSection((Section)i))
                .Margin(0, 0, 0, 12),
            main.WithKey(section.ToString()).Grid(row: 1));
    }

    private Element Editor()
    {
        var draft = (RegisterDraft)current!;
        var title = draft.Subject is { } subject ? $"故人の登録　{subject.NameRaw}" :
            draft.Revision == 0 ? "新しい故人" : NamePairText.Format(draft.Details.Input);
        var saveLabel = pending switch
        {
            Pending.Delete => "ごみ箱に移す",
            Pending.Restore => "復元する",
            _ when draft.Revision == 0 => "まとめて登録",
            _ when draft.RecordNameHistory => "戒名を改訂",
            _ when draft.RemoveName => "戒名・法名を取り消す",
            _ => "保存"
        };
        var header = pending != Pending.Edit ? Badge(saveLabel, true)
            : section == Section.Candidates ? Btn("BackToCandidates", MemorialText.ListTitle + "に戻る", Escape) : null;
        return Detail(title, RegisterEditor(draft).WithKey(draft.Id.ToString("N")), Escape, saveLabel, header);
    }

    private void SelectSection(Section next, int? tableYear = null)
    {
        if (section == next) return;
        if (next == Section.Tables && Allowed(Permission.ExportLedgerPdf))
        {
            Close(() => Runtime.OpenTables(tableYear));
            return;
        }
        Navigate(async ct =>
        {
            if (next == Section.Register) records = await ReadDeceasedAsync(search, trash, ct);
            else await ReadRulesAsync(ct);
            if (next == Section.Rules) await ReadDayRuleAsync(ct);
            EnsureActive(ct);
            SetDraft(next == Section.Rules ? SelectedRule() : null);
            section = next;
        });
    }

    private void SetDraft(Draft? value)
    {
        ResetAutoSave();
        current = original = value;
        pending = Pending.Edit;
        initialPersonName = null;
        lastRelated = null;
        CancelNewPerson();
    }

    private void Update(Draft next)
    {
        if (next.Id != current?.Id || pending != Pending.Edit) return;
        current = original is not null && SameDraft(next, original) ? original : next;
        NotifyDraftChanged();
        if (section is Section.Candidates or Section.Rules) Changed();
        else DetailChanged();
    }

    private static bool SameDraft(Draft first, Draft second) => first.Revision == second.Revision && (first, second) switch
    {
        (RegisterDraft a, RegisterDraft b) => a.Matches(b),
        (RuleDraft a, RuleDraft b) => a.Matches(b),
        _ => false
    };

    private void Prepare(Pending action)
    {
        if (Busy || AutoSaving || Dirty) return;
        pending = action;
        Changed();
    }

    protected override void Escape()
    {
        if (section == Section.Tables) EscapeTable();
        else if (section == Section.Rules) SelectSection(Section.Candidates);
        else if (current is not null) Close(() => SetDraft(null));
    }

    protected override void Discard()
    {
        if (section == Section.Tables) DiscardTable();
        else SetDraft(original is { Revision: > 0 } ? original : null);
    }

    protected override async Task SaveAsync(CancellationToken ct)
    {
        if (section == Section.Tables)
        {
            await SaveTableAsync(ct);
            return;
        }
        var draft = current;
        var action = pending;
        if (draft is null || !CanSave) throw new UseCaseException("INPUT_INCOMPLETE", "未完了の入力を確認してください。");
        if (draft is RuleDraft rule)
        {
            var apply = await CaptureRuleSave(rule)(Operation(rule, SameDraft), ct);
            CheckSelection();
            apply();
            Status = "年忌・忌日の設定を保存しました。";
            return;
        }

        var deceased = (RegisterDraft)draft;
        if (action == Pending.Edit && RemovesRelation(deceased))
        {
            if (!await Runtime.Interaction.ConfirmAsync("関係の解除",
                $"「{deceased.Details.Input.SecularNameRaw}」の過去帳から、選んだ世帯や関係者とのつながりを解除します。", ct))
                throw new OperationCanceledException();
            CheckSelection();
        }
        if (action != Pending.Edit)
        {
            var name = NamePairText.Format(deceased.Details.Input);
            var message = action == Pending.Delete ? $"「{name}」の過去帳をごみ箱に移します。" : $"「{name}」の過去帳を復元します。";
            if (!await Runtime.Interaction.ConfirmAsync("操作の確認", message, ct)) throw new OperationCanceledException();
        }
        else if (deceased.RemoveName)
        {
            if (!await Runtime.Interaction.ConfirmAsync("戒名・法名の取消",
                $"「{deceased.Details.Input.SecularNameRaw}」の戒名・法名を取り消します。", ct))
                throw new OperationCanceledException();
        }
        else if (deceased.RecordNameHistory)
        {
            if (!await Runtime.Interaction.ConfirmAsync("戒名・法名の改訂",
                $"これまでの戒名・法名を履歴に残して「{deceased.Details.Input.DharmaNameRaw}」に改訂します。", ct))
                throw new OperationCanceledException();
        }
        else if (deceased.Revision == 0 && (deceased.Replacements.Count > 0 || deceased.Target is not null))
        {
            if (!await Runtime.Interaction.ConfirmAsync("逝去の登録", RegistrationSummary(deceased), ct))
                throw new OperationCanceledException();
        }

        CheckSelection();
        var operation = Operation((draft, action), static (a, b) => a.action == b.action && SameDraft(a.draft, b.draft));
        var result = await SaveDeceasedAsync(deceased, action, operation, ct);
        var updated = await ReadDeceasedAsync(search, trash, ct);
        CheckSelection();
        if (action == Pending.Edit) await OpenDeceasedAsync(result.Id, ct);
        else SetDraft(null);
        records = updated;
        if (section == Section.Candidates && batch is not null) await CalculateAsync(ct);
        else ClearResults();
        Status = action switch
        {
            Pending.Delete => "過去帳をごみ箱に移しました。",
            Pending.Restore => "過去帳を復元しました。",
            _ => "過去帳を保存しました。"
        };

        void CheckSelection()
        {
            EnsureActive(ct);
            if (current != draft || pending != action)
                throw new UseCaseException("SELECTION_CHANGED", "編集内容が変わりました。選択中の記録を確認してください。");
        }
    }

    private static Element ListArea(Element toolbar, Element records) => Grid(
        [GridSize.Star()], [GridSize.Auto, GridSize.Star()], toolbar.Margin(0, 0, 0, 8), records.Grid(row: 1));

    private static string? OptionalText(string value) => value.Length == 0 ? null : value;
}
