using System.Text;
using CsCheck;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Import;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class CsvImportTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private CsvImportService Imports => new(fixture.Transactions, fixture.Session, fixture.Clock);
    private HouseholdService Homes => new(fixture.Transactions, fixture.Session, fixture.Clock);

    private ValueTask<CsvPreview> Preview(CsvImportKind kind, string text) => Imports.PreviewAsync(new(kind, Encoding.UTF8.GetBytes(text)));

    private async Task<CsvImportResult> Import(CsvImportKind kind, string text)
    {
        var preview = await Preview(kind, text);
        Assert.True(preview.CanApprove, string.Join(" / ", preview.Rows.SelectMany(row => row.Errors)));
        return await Imports.ApproveAsync(new(preview, true));
    }

    [Fact]
    public async Task LegacyReadingIsSkippedAndMissingNumbersAreAssignedAfterCheckingLabelsAndAmounts()
    {
        await fixture.SignInAsync();
        var district = Guid.NewGuid();
        using (var db = fixture.Database.OpenContext())
        {
            db.Add(new BasicLookup { Id = district, Kind = LookupKind.District, Code = "N", LabelRaw = "北地区" });
            await db.SaveChangesAsync();
        }
        var preview = await Preview(CsvImportKind.Household, """
            世帯名,地区コード,読み,維持費,墓の有無,仏数
            甲家,北地区,コウケ,"１２，０００円",あり,３柱
            乙家,N,オツケ,0,false,
            """);
        Assert.True(preview.IgnoredHouseholdReading);
        Assert.True(preview.CanApprove, string.Join(" / ", preview.Rows.SelectMany(row => row.Errors)));
        await Imports.ApproveAsync(new(preview, true));
        var rows = await Homes.ListAsync(districtId: district);
        Assert.Equal(2, rows.Select(row => row.HouseholdCode).Distinct().Count());
        Assert.All(rows, row => Assert.StartsWith("H-", row.HouseholdCode));
        var first = rows.Single(row => row.DisplayNameRaw == "甲家");
        Assert.Equal(12000, first.MaintenanceFeeYen);
        Assert.Equal(GraveStatus.HasGrave, first.GraveStatus);
        Assert.Equal(3, first.BuddhaCountOverride);
        Assert.Equal(GraveStatus.NoGrave, rows.Single(row => row.DisplayNameRaw == "乙家").GraveStatus);
        Assert.Empty(await Homes.ListAsync("コウケ"));
        var invalid = await Preview(CsvImportKind.Household, "世帯名,維持費,墓の有無,仏数\n丙家,-1,,\n丁家,,有,10000\n戊家,,不明,");
        Assert.Equal(3, invalid.InvalidCount);
    }

    [Fact]
    public async Task DryRunValidatesEveryRowAndWritesOnlyLineNumbersAndErrorsToCsv()
    {
        await fixture.SignInAsync();
        var preview = await Preview(CsvImportKind.Household, """
            世帯番号,世帯名,地区コード,備考
            A-01,架空家,,"原文
            次行"
            Ａ-０１,架空別家,,
            B-02,,,
            C-03,架空第三家,未登録,
            D-04,=個人情報,,文字�欠落
            E-05,架空第四家,,あ"い
            F-06,架空第五家,,
            """);
        Assert.False(preview.CanApprove);
        Assert.Equal(6, preview.InvalidCount);
        Assert.Equal([2, 4, 5, 6, 7, 8, 9], preview.Rows.Select(r => r.Line));
        Assert.Empty(preview.Rows[^1].Errors);
        using var errors = new MemoryStream();
        preview.WriteErrors(errors);
        var report = Encoding.UTF8.GetString(errors.ToArray());
        Assert.Contains("重複", report);
        Assert.Contains("世帯名は必須", report);
        Assert.Contains("地区に一致", report);
        Assert.Contains("文字化け", report);
        Assert.Contains("二重引用符", report);
        Assert.DoesNotContain("個人情報", report);
        Assert.Equal("CSV_APPROVAL", await Reject(() => Imports.ApproveAsync(new(preview, true))));
        using var db = fixture.Database.OpenContext();
        Assert.Empty(db.Set<CsvImportBatch>());
        Assert.Empty(db.Set<Household>());
        Assert.Empty(db.Set<AuditEvent>());
        Assert.Empty(db.Set<OperationReceipt>());
        Assert.Equal(0, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
    }

    [Fact]
    public async Task DetectsInvalidBytesWithoutDroppingTheFollowingRowsAndRequiresUnambiguousHeaders()
    {
        await fixture.SignInAsync();
        byte[] broken = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("世帯名,世帯番号\n架空"), 0xed, 0xa0, 0x80,
            .. Encoding.UTF8.GetBytes(",001\n𠮷辻\U000E0100家,002")];
        var preview = await Imports.PreviewAsync(new(CsvImportKind.Household, broken));
        Assert.Equal(1, preview.InvalidCount);
        Assert.Equal("𠮷辻\U000E0100家", preview.Rows[^1].Fields[preview.Headers.IndexOf("世帯名")]);
        Assert.False((await Preview(CsvImportKind.Household, "世帯名,世帯名\n甲,乙")).CanApprove);
        Assert.False((await Preview(CsvImportKind.Household, "世帯名,世帯番号,未知の列\n甲,1,メモ")).CanApprove);
        Assert.False((await Preview(CsvImportKind.Household, "世帯名,世帯番号\n")).CanApprove);
    }

    [Fact]
    public async Task CurrentAndLegacyNameHeadersResolveToOneFieldAndCannotOverwriteEachOther()
    {
        await fixture.SignInAsync();
        await Import(CsvImportKind.Household, "世帯番号,世帯名\nH1,架空家");
        await Import(CsvImportKind.Person, "世帯番号,氏名,生前戒名・法名,戒名・法名読み\nH1,架空花子,釋妙光,しゃくみょうこう");
        await Import(CsvImportKind.Deceased, "世帯番号,俗名,没年月日,日付精度,法名,法名読み\nH1,架空一郎,2001,年,釋慈光,しゃくじこう");
        var query = new SearchDirectoryHandler(fixture.Transactions, fixture.Session);
        var matches = await query.HandleAsync(new("しゃく"), default);
        Assert.Contains(matches.People, p => p.NameRaw == "架空花子" && p.DharmaReadingRaw == "しゃくみょうこう");
        Assert.Equal("しゃくじこう", Assert.Single(matches.Deceased).DharmaReadingRaw);
        var duplicate = await Preview(CsvImportKind.Deceased,
            "世帯番号,俗名,没年月日,日付精度,戒名・法名,法名\nH1,架空次郎,2002,年,新名,旧名");
        Assert.False(duplicate.CanApprove);
        Assert.Contains("重複", string.Join("", duplicate.Rows[0].Errors));
    }

    [Fact]
    public async Task PreviewIsBoundToOneSessionAndOneSnapshotAndRequiresApproval()
    {
        await fixture.SignInAsync("editor");
        const string text = "世帯名,世帯番号\n架空家,1";
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => Preview(CsvImportKind.Household, text).AsTask())).Code);
        await fixture.SignInAsync();
        var stale = await Preview(CsvImportKind.Household, text);
        Assert.Equal("CSV_APPROVAL", await Reject(() => Imports.ApproveAsync(new(stale, false))));
        await fixture.SignInAsync();
        Assert.Equal("CSV_RECHECK", await Reject(() => Imports.ApproveAsync(new(stale, true))));
        var changed = await Preview(CsvImportKind.Household, text);
        await Homes.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new("別家", HouseholdCode: "１")));
        Assert.Equal("CSV_RECHECK", await Reject(() => Imports.ApproveAsync(new(changed, true))));
        Assert.False((await Preview(CsvImportKind.Household, text)).CanApprove);
        Assert.Empty(await Imports.GetHistoryAsync());
        Assert.Equal("別家", Assert.Single(await Homes.ListAsync()).DisplayNameRaw);
    }

    [Fact]
    public async Task ShiftJisMappingAndLinkedRecordsPreserveOriginalDatesAndUndoInDependencyOrder()
    {
        await fixture.SignInAsync();
        var source = CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetBytes("寺番号,名称,代表者氏名,備考\r\nＨ01,架空家,架空本人,\"旧,名\"\"と\r\n改行\"");
        var preview = await Imports.PreviewAsync(new(CsvImportKind.Household, source,
            new Dictionary<string, string> { ["世帯番号"] = "寺番号", ["世帯名"] = "名称" }));
        Array.Clear(source);
        Assert.Equal("Shift_JIS", preview.EncodingName);
        var homes = await Imports.ApproveAsync(new(preview, true));
        var home = Assert.Single(await Homes.SearchAsync());
        Assert.Equal("旧,名\"と\r\n改行", home.Input.NoteRaw);
        Assert.NotNull(home.Input.RepresentativePersonId);
        var people = await Import(CsvImportKind.Person, "世帯番号,氏名,生年月日,続柄,生前法名\nH01,架空親族,１９４５年,親族,架空法名");
        var invalid = await Preview(CsvImportKind.Deceased, """
            世帯番号,俗名,没年月日,日付精度,名簿氏名
            H01,架空本人,2020,年,架空本人
            H01,架空親族,2020-02-29,年,架空親族
            H01,架空故人,2021/2/29,年月日,
            H02,架空不明,2021,年,
            H01,架空祖母,旧暦三月,,
            """);
        Assert.Equal(5, invalid.InvalidCount);
        Assert.Contains("代表者", string.Join("", invalid.Rows[0].Errors));
        var deaths = await Import(CsvImportKind.Deceased, """
            世帯番号,俗名,没年月日,日付精度,名簿氏名,法名
            H01,架空親族,2020-02-29,年月日,架空親族,架空法名
            H01,架空祖母,旧暦三月,原文のみ,,架空祖母法名
            H01,架空祖父,昭和元年,原文のみ,,
            H01,架空先祖,１９９９年９月,年月,,
            """);
        Assert.Equal(4, (await Homes.GetAsync(home.Id))!.LinkedDeceasedCount);
        Assert.Equal(4, Assert.Single(await Homes.ListAsync()).EffectiveBuddhaCount);
        var site = Guid.NewGuid();
        var burial = new BurialService(fixture.Transactions, fixture.Session, fixture.Clock);
        await burial.SaveSiteAsync(new(Guid.NewGuid(), site, 0, new("架空墓地", BurialSiteKind.Cemetery)));
        var invalidPlots = await Preview(CsvImportKind.BurialSpace, """
            施設名,区画番号,種別,使用状況,階層,世帯番号
            架空墓地,Ａ-1,合葬区画,空き,,H01
            架空墓地,Ａ-2,納骨壇,使用中,存在しない階層,H01
            """);
        Assert.Contains("使用中", string.Join("", invalidPlots.Rows[0].Errors));
        Assert.Contains("階層", string.Join("", invalidPlots.Rows[1].Errors));
        var plots = await Import(CsvImportKind.BurialSpace, "施設名,区画番号,種別,使用状況,世帯番号\n架空墓地,Ａ-01,墓所区画,使用中,H01");
        Assert.False((await Preview(CsvImportKind.BurialSpace, "施設名,区画番号,種別,使用状況\n架空墓地,A-01,墓所区画,空き")).CanApprove);
        using (var db = fixture.Database.OpenContext())
        {
            Assert.Equal(home.Id, db.Set<BurialRight>().Single().HouseholdId);
            var member = db.Set<Person>().Single(p => p.NameRaw == "架空親族");
            Assert.Equal(DatePrecision.Year, member.BirthDate!.Precision);
            Assert.Equal("１９４５年", member.BirthDate.RawText);
            Assert.Null(member.BirthDate.Month);
            var dharma = Assert.Single(db.Set<DharmaNameRecord>().Where(name => name.PersonId == member.Id));
            Assert.Equal(DharmaNameKind.Living, dharma.Kind);
            var records = db.Set<DeceasedRecord>().ToDictionary(row => row.SecularNameRaw, row => row.DeathDate);
            Assert.Equal(new DateOnly(2020, 2, 29), records["架空親族"].GetDateOrNull());
            Assert.Equal(CalendarKind.Lunisolar, records["架空祖母"].SourceCalendar);
            Assert.Equal(DatePrecision.Unknown, records["架空祖母"].Precision);
            Assert.Null(records["架空祖父"].GregorianYear);
            Assert.Equal(DatePrecision.YearMonth, records["架空先祖"].Precision);
            Assert.Null(records["架空先祖"].Day);
        }
        Assert.Equal("CSV_BATCH_IN_USE", await Reject(() => Imports.UndoAsync(new(Guid.NewGuid(), homes.BatchId, true))));
        Assert.Equal("CSV_BATCH_IN_USE", await Reject(() => Imports.UndoAsync(new(Guid.NewGuid(), people.BatchId, true))));
        foreach (var batch in new[] { plots, deaths, people, homes })
            await Imports.UndoAsync(new(Guid.NewGuid(), batch.BatchId, true, "架空の取消"));
        Assert.Empty(await Homes.ListAsync());
        Assert.Empty(await burial.ListAsync());
        Assert.All(await Imports.GetHistoryAsync(), b => Assert.Equal("架空の取消", b.CancelReason));
    }

    [Fact]
    public async Task ThousandRowsExceedingTheOrdinaryCommandLimitKeepOneReceiptAndOneSnapshot()
    {
        await fixture.SignInAsync();
        var note = new string('架', 400);
        var data = "世帯名,備考\n" + string.Join("\n", Enumerable.Range(1, 1000).Select(i => $"仮{i}家,{note}"));
        var batch = await Import(CsvImportKind.Household, data);
        Assert.Equal(1000, batch.RowCount);
        using var db = fixture.Database.OpenContext();
        Assert.Equal(1000, db.Set<Household>().Count(h => h.ImportBatchId == batch.BatchId && h.NoteRaw == note));
        Assert.Equal(1000, db.Set<Household>().Where(h => h.HouseholdCode != null).Select(h => h.HouseholdCode).Distinct().Count());
        Assert.Single(db.Set<OperationReceipt>());
        Assert.Equal(1, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
    }

    [Fact]
    public async Task ANewKinshipPreventsUndoingTheImportedPeople()
    {
        await fixture.SignInAsync();
        await Import(CsvImportKind.Household, "世帯番号,世帯名\n1,架空家");
        var people = await Import(CsvImportKind.Person, "世帯番号,氏名\n1,架空親\n1,架空子");
        using var db = fixture.Database.OpenContext();
        var ids = db.Set<Person>().Where(person => person.ImportBatchId == people.BatchId).Select(person => person.Id).ToArray();
        db.Add(new KinshipLink { Id = Guid.NewGuid(), FirstPersonId = ids[0], SecondPersonId = ids[1] });
        await db.SaveChangesAsync();
        Assert.Equal("CSV_BATCH_IN_USE", await Reject(() => Imports.UndoAsync(new(Guid.NewGuid(), people.BatchId, true))));
        Assert.Equal(2, db.Set<Person>().Count(person => person.ImportBatchId == people.BatchId));
        Assert.Null(db.Set<CsvImportBatch>().Single(batch => batch.Id == people.BatchId).CancelledAtUtc);
    }

    [Fact]
    public async Task LaterEditsPreventRemovingEvenAnUnchangedSiblingInTheBatch()
    {
        await fixture.SignInAsync();
        var import = await Import(CsvImportKind.Household, "世帯番号,世帯名\n1,架空甲\n2,架空乙");
        var row = (await Homes.SearchAsync("架空甲")).Single();
        await Homes.SaveAsync(new(Guid.NewGuid(), row.Id, row.Revision, row.Input with { NoteRaw = "後日の編集" }));
        Assert.Equal("CSV_BATCH_CHANGED", await Reject(() => Imports.UndoAsync(new(Guid.NewGuid(), import.BatchId, true))));
        Assert.Equal(2, (await Homes.ListAsync()).Count);
        Assert.Equal("後日の編集", (await Homes.GetAsync(row.Id))!.Input.NoteRaw);
        Assert.Null(Assert.Single(await Imports.GetHistoryAsync()).CancelledAt);
    }

    [Fact]
    public async Task BatchRetriesAfterMidWriteFailureAndUndoAreAtomicAndIdempotent()
    {
        await Gen.Int[2, 11].SampleAsync(async size =>
        {
            using var workspace = new WorkspaceFixture();
            await workspace.SignInAsync();
            var homes = new HouseholdService(workspace.Transactions, workspace.Session);
            var imports = new CsvImportService(workspace.Transactions, workspace.Session);
            var prior = await homes.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new("取込前の世帯")));
            var csv = "世帯名,世帯番号,代表者氏名\n" + string.Join("\n", Enumerable.Range(1, size).Select(i => $"架空{i}家,Ｎ{i:000},架空{i}太郎"));
            var preview = await imports.PreviewAsync(new(CsvImportKind.Household, Encoding.UTF8.GetBytes(csv)));
            Assert.True(preview.CanApprove, string.Join(" / ", preview.Rows.SelectMany(row => row.Errors)));
            var submit = new ApproveCsvImport(preview, true);
            using (var db = workspace.Database.OpenContext())
            {
                db.Database.ExecuteSqlRaw("""
                    CREATE TRIGGER FailAfterFirst BEFORE INSERT ON Household
                    WHEN EXISTS (SELECT 1 FROM Household WHERE ImportBatchId = NEW.ImportBatchId)
                    BEGIN SELECT RAISE(ABORT, 'fixture'); END;
                    """);
                try { Assert.Equal("CONSTRAINT_FAILED", await Reject(() => imports.ApproveAsync(submit))); }
                finally { db.Database.ExecuteSqlRaw("DROP TRIGGER FailAfterFirst;"); }
                Assert.False(db.Set<CsvImportBatch>().Any(row => row.Id == preview.BatchId));
                Assert.False(db.Set<OperationReceipt>().Any(row => row.OperationId == preview.BatchId));
                Assert.False(db.Set<AuditEvent>().Any(row => row.OperationId == preview.BatchId));
                Assert.Empty(db.Set<Person>());
                Assert.Single(db.Set<Household>());
            }
            var saved = await imports.ApproveAsync(submit);
            Assert.Equal(saved, await imports.ApproveAsync(submit));
            Assert.Equal(size + 1, (await homes.ListAsync()).Count);
            var cancel = new UndoCsvImport(Guid.NewGuid(), saved.BatchId, true);
            var undone = await imports.UndoAsync(cancel);
            Assert.Equal(undone, await imports.UndoAsync(cancel));
            Assert.Equal(saved, await imports.ApproveAsync(submit));
            Assert.Equal(prior.HouseholdId, Assert.Single(await homes.ListAsync()).Id);
            using var check = workspace.Database.OpenContext();
            Assert.Empty(check.Set<PersonHouseholdLink>());
            Assert.Empty(check.Set<Person>());
            Assert.Equal(2, check.Set<AuditEvent>().Count(row => row.EntityType == nameof(CsvImportBatch) && row.EntityId == saved.BatchId));
            Assert.Equal(saved.ContentSequence + 1, check.Set<DatasetMetadata>().Single().ContentChangeSequence);
        }, iter: 8, threads: 1);
    }

    private static async Task<string> Reject(Func<ValueTask<CsvImportResult>> action) =>
        (await Assert.ThrowsAsync<UseCaseException>(() => action().AsTask())).Code;

    public void Dispose() => fixture.Dispose();
}
