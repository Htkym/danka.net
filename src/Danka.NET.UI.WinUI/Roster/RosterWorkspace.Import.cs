using System.Security.Cryptography;
using Danka.NET.Application.Import;
using Danka.NET.Application.Common;

namespace Danka.NET.UI.WinUI;

internal sealed partial class RosterWorkspace
{
    private bool importing;
    private CsvImportKind importKind;
    private string importName = "";
    private CsvPreview? preview;
    private CsvPreviewRow? importLine;
    private IReadOnlyList<CsvImportHistoryItem>? importHistory;
    private CsvImportHistoryItem? importBatch;
    private string importNote = "";

    private void OpenImport()
    {
        Select(null);
        ClearImport();
        importing = true;
        importKind = filter.People ? CsvImportKind.Person : CsvImportKind.Household;
    }

    private void ClearImport()
    {
        importing = false;
        importName = importNote = "";
        importLine = null;
        preview = null;
        importHistory = null;
        importBatch = null;
    }

    private void CloseImportDetail()
    {
        if (importLine is null && importBatch is null) { ClearImport(); return; }
        importLine = null;
        importBatch = null;
        importNote = "";
    }

    private static string ImportTitle(CsvImportKind kind) => kind switch
    {
        CsvImportKind.Household => "世帯",
        CsvImportKind.Person => "人物",
        CsvImportKind.Deceased => "過去帳",
        CsvImportKind.BurialSpace => "墓所区画",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private Element ImportView()
    {
        var history = importHistory;
        return WithToolbar(Toolbar(
            Btn("CsvBack", "‹　名簿", () => Close(ClearImport)).SubtleButton(),
            Switcher("CsvPage", ["CSV取込", "取込履歴・取消"], history is null ? 0 : 1,
                page => Navigate(async ct =>
                {
                    var records = page == 1 ? await LoadHistoryAsync(ct) : null;
                    importHistory = records;
                    importLine = null;
                    importBatch = null;
                    importNote = "";
                })),
            history is null ? Choice("CsvKind", "取込先", Enum.GetValues<CsvImportKind>(), importKind, ImportTitle, kind =>
            {
                if (Busy) return;
                importKind = kind;
                preview = null;
                importLine = null;
                importName = Status = Error = "";
                Changed();
            }).Width(140) : null,
            history is null ? Btn("CsvTemplate", "テンプレートを保存…", () => Run(ct => WriteCsvAsync(null, ct))) : null,
            history is null ? Btn("CsvPick", preview is null ? "CSVを選んで検査…" : "選び直して再検査…", () => Run(PickCsvAsync),
                primary: preview is null) : null),
            history is null ? PreviewView() : HistoryView(history));
    }

    private Element PreviewView()
    {
        if (preview is not { } data)
        {
            var note = importKind switch
            {
                CsvImportKind.Household => "世帯番号が空欄のときは自動で番号を付けます。人物や過去帳の取込にも使う場合は同じ番号を指定してください。",
                CsvImportKind.Person => "登録済みの世帯番号を使用します。生年月日は年だけでも登録できます。",
                CsvImportKind.Deceased => "登録済みの人物には名簿氏名を指定します。換算前の日付は日付精度を「原文のみ」にしてください。",
                _ => "階層名は上位から / で区切ります。世帯番号を指定すると使用権も登録します。"
            };
            return FormScroll(VStack(12, Label("取込前の検査", 20, true),
                Label("UTF-8・Shift_JIS　32 MiB、5万行まで"),
                Label("必須の列　" + string.Join("、", CsvLayout.For(importKind).Required), 16, true),
                Label(note), Label("全行の検査後、承認すると台帳に登録されます。")).Margin(24));
        }
        var warnings = data.InvalidCount;
        var columns = new List<(string, double, Func<CsvPreviewRow, object?>)>
        {
            ("元の行", 80, row => row.Line),
            ("検査結果", warnings == 0 ? 108 : 340, row => row.Errors.IsEmpty ? "登録できます" : string.Join("　", row.Errors))
        };
        for (var i = 0; i < data.Headers.Length; i++)
        {
            var position = i;
            columns.Add((data.Headers[i], 156, row => position < row.Fields.Length ? row.Fields[position] : ""));
        }
        var table = Table("CsvRows", data.Rows, r => r.Line.ToString(), row =>
        {
            if (Busy || preview != data) return;
            importLine = row;
            Changed();
        }, columns.ToArray());
        return WithToolbar(Toolbar(
            data.IgnoredHouseholdReading ? Label("世帯の読みは廃止されたため取り込みません。").AutomationId("CsvIgnoredReading") : null,
            Label($"{importName}　{data.EncodingName}　{data.Rows.Length:N0} 行"),
            Badge(warnings == 0 ? "エラーなし" : $"要修正 {warnings:N0} 行", warnings > 0).AutomationId(warnings == 0 ? "CsvReady" : "CsvBlocked"),
            warnings > 0 ? Btn("CsvErrors", "エラーCSVを保存…", () => Run(ct => WriteCsvAsync(data, ct))) : null,
            Btn("CsvApprove", "確認して登録…", () => Run(ct => ApproveImportAsync(data, ct)), data.CanApprove, true)),
            Split(table, importLine is null ? null : PreviewDetail));
    }

    private Element PreviewDetail()
    {
        var row = importLine!;
        var fields = preview!.Headers.Select((name, i) => VStack(2, Label(name, 12, true),
            Label(i < row.Fields.Length ? row.Fields[i] : "")).WithKey(name));
        return Detail($"元のCSV　{row.Line}行目", VStack(8,
            row.Errors.IsEmpty ? Badge("登録できます") : Label(string.Join("\n", row.Errors)), VStack(8, fields.ToArray())), Escape);
    }

    private Element HistoryView(IReadOnlyList<CsvImportHistoryItem> rows)
    {
        var table = Table("CsvBatches", rows, b => b.Id.ToString("N"),
            item => Close(() => { importBatch = importHistory?.FirstOrDefault(row => row.Id == item.Id); importNote = ""; }),
            ("取込日時", 192, b => b.ImportedAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss")),
            ("対象", 100, b => ImportTitle(b.Kind)), ("件数", 84, b => b.Rows), ("文字コード", 116, b => b.EncodingName),
            ("状態", 112, b => b.CancelledAt.HasValue ? "取消済み" : "登録済み"), ("取消メモ", 256, b => b.CancelReason));
        return Split(table, importBatch is null ? null : HistoryDetail);
    }

    private Element HistoryDetail()
    {
        var batch = importBatch!;
        return Detail($"{ImportTitle(batch.Kind)}　{batch.Rows:N0} 件", VStack(12,
            Label(batch.ImportedAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss") + "　" + batch.EncodingName),
            Label($"取込ID　{batch.Id}", 12),
            batch.CancelledAt is { } time ? VStack(8, Badge("取消済み"), Label(time.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss")),
                batch.CancelReason is { Length: > 0 } note ? Label("取消メモ　" + note) : null) :
                VStack(8, Label("取り込みの取り消し", 16, true),
                    Label("この取込で作成した記録をすべて削除します。取込後に編集や関連付けがある場合は取り消せません。"),
                    Field("CsvUndoNote", "取消メモ（任意）", importNote, text =>
                    {
                        if (Busy || importBatch != batch) return;
                        importNote = text;
                        DetailChanged();
                    }))), Escape, "この取込を取り消す…",
            footer: !Dirty && CanSave ? Btn("CsvUndo", "この取込を取り消す…", () => Run(UndoImportAsync)) : null);
    }

    private async Task PickCsvAsync(CancellationToken ct)
    {
        var kind = importKind;
        if (await Runtime.Files.ChooseCsvAsync(ct) is not { } selected) return;
        try
        {
            EnsureActive(ct);
            var report = await Send(Permission.PortableExportOrImport,
                (bus, token) => bus.SendAsync(new PreviewCsvImport(kind, selected.Bytes), token), ct);
            if (!importing || importKind != kind || importHistory is not null) return;
            preview = report;
            importLine = null;
            importName = selected.Name;
        }
        finally { CryptographicOperations.ZeroMemory(selected.Bytes); }
    }

    private async Task WriteCsvAsync(CsvPreview? report, CancellationToken ct)
    {
        var kind = importKind;
        var fileName = ImportTitle(kind) + (report is null ? "取込テンプレート" : "取込エラー");
        var path = await Runtime.Files.ChooseOutputPathAsync(fileName, ".csv", ct);
        if (path is null) return;
        EnsureActive(ct);
        await Send(Permission.PortableExportOrImport, (bus, token) => bus.SendAsync(new ExportImportCsv(path, kind, report), token), ct);
        await Runtime.Files.OfferOutputActionsAsync(path, ct);
    }

    private async Task ApproveImportAsync(CsvPreview report, CancellationToken ct)
    {
        if (preview != report || !report.CanApprove) return;
        var count = report.Rows.Length;
        var message = $"{importName}\n{ImportTitle(report.Kind)}　{count:N0} 件\n検査した内容を一括登録します。";
        if (!await Runtime.Interaction.ConfirmAsync("取込内容を承認しますか。", message, ct)) return;
        EnsureActive(ct);
        if (preview != report) return;
        var saved = await Send(Permission.PortableExportOrImport, (bus, token) => bus.SendAsync(new ApproveCsvImport(report, true), token), ct);
        await LoadResultAsync(saved, ct);
    }

    private async Task UndoImportAsync(CancellationToken ct)
    {
        if (!CanSave || importBatch is not { } batch) return;
        var note = importNote;
        var operation = Operation((batch.Id, note));
        if (!await Runtime.Interaction.ConfirmAsync("この取込を取り消しますか。",
            $"{ImportTitle(batch.Kind)}　{batch.Rows:N0} 件\n{batch.ImportedAt.ToLocalTime():yyyy/MM/dd HH:mm:ss}", ct)) return;
        EnsureActive(ct);
        if (importBatch != batch || note != importNote) return;
        var saved = await Send(Permission.DeleteOrRestore,
            (bus, token) => bus.SendAsync(new UndoCsvImport(operation, batch.Id, true, Optional(note)), token), ct);
        await LoadResultAsync(saved, ct);
    }

    private Task<IReadOnlyList<CsvImportHistoryItem>> LoadHistoryAsync(CancellationToken ct) =>
        Send(Permission.PortableExportOrImport, (bus, token) => bus.SendAsync(new GetCsvImportHistory(), token), ct);

    private async Task LoadResultAsync(CsvImportResult saved, CancellationToken ct)
    {
        var history = await LoadHistoryAsync(ct);
        var entry = history.SingleOrDefault(b => b.Id == saved.BatchId);
        if (entry is null || entry.CancelledAt.HasValue != saved.Cancelled || saved.RowCount != entry.Rows)
            throw new UseCaseException("CSV_RESULT", "保存結果を確認できません。取込履歴を再確認してください。");
        names.Clear();
        await ReadListAsync(filter, ct);
        EnsureActive(ct);
        ClearImport();
        importing = true;
        importHistory = history;
        Status = saved.Cancelled ? $"{saved.RowCount:N0}件の取込を取り消しました。" : $"{saved.RowCount:N0}件を登録しました。";
    }
}
