using Danka.NET.Application.Common;
using Danka.NET.Application.Memorial;
using Danka.NET.Domain.Memorial;

namespace Danka.NET.UI.WinUI;

internal sealed partial class MemorialWorkspace : WorkspaceComponent
{
    private enum Section { Register, Candidates, Rules }
    private enum Pending { Edit, Delete, Restore, Confirm, Retire }
    private abstract record Draft(Guid Id, long Revision);
    private Section section;
    private Draft? current, original;
    private Pending pending;
    private string reason = "";
    private IReadOnlyList<MemorialRuleDetails> rules = [];

    private bool NeedsReason => current is { Revision: > 0 } && (pending != Pending.Edit || current != original);
    protected override bool Dirty => pending != Pending.Edit || current != original || initialPersonName is not null || HasNewPersonChanges;
    protected override bool CanSave => Dirty && initialPersonName is null && !HasNewPersonChanges && (!NeedsReason || !string.IsNullOrWhiteSpace(reason))
        && (pending switch
        {
            Pending.Delete or Pending.Restore => Allowed(Permission.DeleteOrRestore),
            Pending.Confirm or Pending.Retire => Allowed(Permission.ConfirmMemorialRules),
            _ => current switch
            {
                RegisterDraft register => !register.Details.IsDeleted && Allowed(Permission.EditLedger) && register.Ready,
                DayDraft days => Allowed(Permission.ConfirmMemorialRules) && !string.IsNullOrWhiteSpace(days.Confirmation),
                RuleDraft rule => rule.Status == RuleSetStatus.Draft && Allowed(Permission.ConfirmMemorialRules),
                _ => false
            }
        });

    protected override async Task LoadAsync(CancellationToken ct)
    {
        var id = Runtime.TakeTarget(Area.Memorial, out var registerDeath);
        records = await ReadDeceasedAsync(search, trash, ct);
        if (id is null) return;
        if (registerDeath)
        {
            StartDeceased();
            await SelectSubjectAsync((RegisterDraft)current!, id.Value, ct);
        }
        else await OpenDeceasedAsync(id.Value, ct);
    }

    protected override Element View()
    {
        var main = section switch
        {
            Section.Register => Register(),
            Section.Candidates => Candidates(),
            _ => Rules()
        };
        return Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
            Switcher("MemorialSections", ["過去帳", "年忌候補", "年忌規則"], (int)section, i => SelectSection((Section)i))
                .Margin(0, 0, 0, 12),
            Split(main.WithKey(section.ToString()), current is null ? null : Editor).Grid(row: 1));
    }

    private Element Editor()
    {
        var title = current switch
        {
            RegisterDraft d when d.Revision == 0 => "新しい故人",
            RegisterDraft d => d.Details.Input.SecularNameRaw,
            DayDraft => "忌日と初盆の設定",
            RuleDraft r when r.Revision == 0 => r.NewVersion ? "新しい規則版" : "新しい年忌規則",
            RuleDraft r => $"{r.Name}　第{r.Version}版",
            _ => throw new InvalidOperationException()
        };
        var body = current switch
        {
            RegisterDraft d => RegisterEditor(d),
            RuleDraft r => RuleEditor(r),
            DayDraft days => DayRuleEditor(days),
            _ => throw new InvalidOperationException()
        };
        var saveLabel = pending switch
        {
            Pending.Delete => "ごみ箱に移す",
            Pending.Restore => "復元する",
            Pending.Confirm => "規則を確定",
            Pending.Retire => "規則を廃止",
            _ when current is DayDraft => "設定を確定",
            _ when current is RegisterDraft { Revision: 0 } => "まとめて登録",
            _ => current is RuleDraft ? "下書きを保存" : "保存"
        };
        var header = pending != Pending.Edit ? Badge(saveLabel, true)
            : section == Section.Candidates ? Btn("BackToCandidates", "年忌候補に戻る", Escape) : null;
        return Detail(title, body.WithKey(current.Id.ToString("N")), Escape, saveLabel,
            NeedsReason ? reason : null, NeedsReason ? value => { reason = value; DetailChanged(); } : null, header);
    }

    private void SelectSection(Section next)
    {
        if (section == next) return;
        Navigate(async ct =>
        {
            if (next == Section.Register) records = await ReadDeceasedAsync(search, trash, ct);
            else ReplaceRules(await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetMemorialRules(), token), ct));
            if (next == Section.Rules) await ReadDayRuleAsync(ct);
            SetDraft(null);
            section = next;
        });
    }

    private void SetDraft(Draft? value)
    {
        current = original = value;
        pending = Pending.Edit;
        reason = "";
        initialPersonName = null;
        CancelNewPerson();
    }

    private void Update(Draft next)
    {
        if (next.Id != current?.Id || pending != Pending.Edit) return;
        current = original is not null && SameDraft(next, original) ? original : next;
        if (current == original) reason = "";
        if (section == Section.Candidates) Changed();
        else DetailChanged();
    }

    private static bool SameDraft(Draft first, Draft second) => first.Revision == second.Revision && (first, second) switch
    {
        (RegisterDraft a, RegisterDraft b) => a.Matches(b),
        (RuleDraft a, RuleDraft b) => a.Matches(b),
        (DayDraft a, DayDraft b) => a == b,
        _ => false
    };

    private void Prepare(Pending action)
    {
        if (Busy || Dirty) return;
        pending = action;
        Changed();
    }

    protected override void Escape()
    {
        if (current is not null) Close(() => SetDraft(null));
    }

    protected override void Discard() => SetDraft(original is { Revision: > 0 } ? original : null);

    protected override async Task SaveAsync(CancellationToken ct)
    {
        var draft = current;
        var action = pending;
        var why = reason;
        if (draft is null || !CanSave) throw new UseCaseException("INPUT_INCOMPLETE", "未完了の入力と変更理由を確認してください。");
        if (action != Pending.Edit)
        {
            var message = (draft, action) switch
            {
                (RegisterDraft d, Pending.Delete) => $"「{d.Details.Input.SecularNameRaw}」の過去帳をごみ箱に移します。",
                (RegisterDraft d, Pending.Restore) => $"「{d.Details.Input.SecularNameRaw}」の過去帳を復元します。",
                (RuleDraft r, Pending.Confirm) => $"「{r.Name}」の第{r.Version}版を確定します。確定後は編集できません。",
                (RuleDraft r, Pending.Retire) => $"「{r.Name}」の第{r.Version}版を廃止します。年忌候補の算定に使えなくなります。",
                _ => throw new InvalidOperationException()
            };
            var confirmed = await Runtime.Interaction.ConfirmAsync("操作の確認", message, ct);
            EnsureActive(ct);
            if (!confirmed) throw new OperationCanceledException();
        }

        else if (draft is RegisterDraft { Revision: 0 } registration &&
            (registration.Replacements.Count > 0 || registration.Target is not null))
        {
            var confirmed = await Runtime.Interaction.ConfirmAsync("逝去の登録", RegistrationSummary(registration), ct);
            EnsureActive(ct);
            if (!confirmed) throw new OperationCanceledException();
        }

        CheckSelection();
        var operation = Operation((draft, action, why), static (a, b) =>
            a.action == b.action && a.why == b.why && SameDraft(a.draft, b.draft));
        if (draft is RegisterDraft deceased)
        {
            var result = await SaveDeceasedAsync(deceased, action, why, operation, ct);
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
        }
        else if (draft is DayDraft days)
        {
            var policy = new DaySchedulePolicy(days.Inclusive, Integer(days.Month, "初盆の月"), Integer(days.Day, "初盆の日"), days.After);
            if (!policy.IsValid) throw new UseCaseException("DATE_INVALID", "毎年存在する月日を指定してください。");
            if (!await Runtime.Interaction.ConfirmAsync("忌日の数え方を確定しますか。",
                $"{Describe(policy)}。すべての過去帳の忌日表に適用します。", ct)) return;
            CheckSelection();
            var command = new ConfirmDayRule(operation, days.PreviousVersion, policy, days.Confirmation);
            var result = await Send(Permission.ConfirmMemorialRules, (bus, token) => bus.SendAsync(command, token), ct);
            CheckSelection();
            dayRule = result;
            SetDraft(null);
            Status = $"忌日の設定を第{result.Version}版として確定しました。";
        }
        else if (draft is RuleDraft rule)
        {
            await SaveRuleAsync(rule, action, why, operation, ct);
            var updated = await Send(Permission.Read, (bus, token) => bus.SendAsync(new GetMemorialRules(), token), ct);
            var saved = updated.SingleOrDefault(r => r.Id == rule.Id)
                ?? throw new UseCaseException("RULE_NOT_FOUND", "保存した規則版を確認できません。もう一度保存してください。");
            CheckSelection();
            ReplaceRules(updated);
            SetDraft(RuleDraft.From(saved));
            Status = action switch
            {
                Pending.Confirm => "年忌規則を確定しました。",
                Pending.Retire => "年忌規則を廃止しました。",
                _ => "年忌規則の下書きを保存しました。"
            };
        }

        void CheckSelection()
        {
            EnsureActive(ct);
            if (current != draft || pending != action || reason != why)
                throw new UseCaseException("SELECTION_CHANGED", "編集内容が変わりました。選択中の記録を確認してください。");
        }
    }

    private static Element Pair(Element first, Element second) => Grid(
        [GridSize.Star(), GridSize.Px(8), GridSize.Star()], [GridSize.Auto], first, second.Grid(column: 2));

    private static Element ListArea(Element toolbar, Element records) => Grid(
        [GridSize.Star()], [GridSize.Auto, GridSize.Star()], toolbar.Margin(0, 0, 0, 8), records.Grid(row: 1));

    private static string? OptionalText(string value) => value.Length == 0 ? null : value;
}
