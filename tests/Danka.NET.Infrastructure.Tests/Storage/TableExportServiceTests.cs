using Danka.NET.Application.Common;
using Danka.NET.Application.Tables;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Tables;
using Danka.NET.Infrastructure.Pdf;
using Danka.NET.Infrastructure.Storage;
using Danka.NET.Infrastructure.Tests.Pdf;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class TableExportServiceTests : IDisposable
{
    private readonly WorkspaceFixture workspace = new();
    private TableExportService Service => new(workspace.Transactions, workspace.Session, new ReportPdfRenderer(),
        new OutputFileStore(), workspace.Clock);

    [Fact]
    public async Task AnniversaryColumnsUseConfirmedDatesAndTheTempleRuleInDescendingOrder()
    {
        await workspace.SignInAsync("editor");
        await using (var db = workspace.Database.OpenContext())
        {
            DatasetDefaults.Seed(db, workspace.AdministratorId, workspace.Clock.GetUtcNow());
            foreach (var (year, month, day, confirmed) in new[]
            {
                (1995, 12, 29, true), (1928, 2, 6, true), (1991, 3, 18, true),
                (1978, 1, 4, true), (1995, 8, 13, true), (1978, 2, 1, false)
            })
            {
                var person = new Person { Id = Guid.NewGuid(), NameRaw = $"架空{month}月{day}日" };
                db.Add(person);
                db.Add(new DeceasedRecord
                {
                    Id = Guid.NewGuid(), PersonId = person.Id, SecularNameRaw = person.NameRaw,
                    DeathDate = new HistoricalDate
                    {
                        Precision = DatePrecision.FullDate, SourceCalendar = CalendarKind.Gregorian,
                        GregorianBasis = GregorianBasis.ExplicitGregorian, GregorianYear = year, Month = month, Day = day,
                        VerificationStatus = confirmed ? VerificationStatus.Confirmed : VerificationStatus.Unverified,
                        VerifiedByUserId = confirmed ? workspace.AdministratorId : null,
                        VerifiedAtUtc = confirmed ? workspace.Clock.GetUtcNow() : null
                    }
                });
            }
            await db.SaveChangesAsync();
        }
        var definition = (await Service.ListAsync()).Single(t => t.BuiltInKey == "nenkaibyou").Definition;
        var report = await Service.RowsAsync(new(definition, 2027));
        Assert.Equal("令和九年　年回表", report.Title);
        Assert.Equal(["百回忌", "五十回忌", "三十七回忌", "三十三回忌"], report.Groups.Select(g => g.Title));
        Assert.Equal(["昭和三年", "昭和五十三年", "平成三年", "平成七年"], report.Groups.Select(g => g.Subtitle));
        Assert.Equal(["八月十三日", "十二月二十九日"], report.Groups.Last().Rows.Select(r => r.Cells[1]));
        Assert.Equal("架空2月6日", Assert.Single(report.Groups.First().Rows).Cells[0]);
        var filtered = await Service.RowsAsync(new(definition with
        {
            Selection = definition.Selection with { IncludeUnconfirmedDates = true, IncludedAnniversaryNumbers = [50, 7] },
            Layout = definition.Layout with { SkipEmptyGroups = false }
        }, 2027, [report.Groups[1].Rows[0].Id]));
        Assert.Equal("二月一日", Assert.Single(filtered.Groups.First().Rows).Cells[1]);
        Assert.Empty(filtered.Groups.Last().Rows);
    }

    [Fact]
    public async Task ManualSelectionPreservesOrderAndOnlyTheVerifiedPreviewIsExported()
    {
        await workspace.SignInAsync("editor");
        var first = Guid.NewGuid();
        var last = Guid.NewGuid();
        await using (var db = workspace.Database.OpenContext())
        {
            db.Add(new Person { Id = first, NameRaw = "架空太郎", ReadingRaw = "たろう", NoteRaw = "内部情報" });
            db.Add(new Person { Id = last, NameRaw = "架空花子", ReadingRaw = "はなこ" });
            await db.SaveChangesAsync();
        }
        var source = TableTemplates.Default("manual-vertical");
        var definition = source with { Selection = source.Selection with { SavedTargetIds = [last, first] } };
        var request = new GetTableRows(definition, 2027);
        var rows = await Service.RowsAsync(request);
        Assert.Equal([last, first], Assert.Single(rows.Groups).Rows.Select(r => r.Id));
        Assert.DoesNotContain("内部情報", rows.Groups.SelectMany(g => g.Rows).SelectMany(r => r.Cells));
        using var preview = await Service.PreviewAsync(new(request, rows.ContentSequence));
        var path = Path.Combine(GuidePdfRendererTests.CreateArtifactDirectory(), $"{Guid.NewGuid():N}.pdf");
        try
        {
            var export = new ExportTablePdf(preview, path);
            var denied = await Assert.ThrowsAsync<UseCaseException>(() => Service.ExportAsync(export).AsTask());
            Assert.Equal("PERSONAL_DATA_EXPORT_NOT_CONFIRMED", denied.Code);
            Assert.False(File.Exists(path));
            await Service.ExportAsync(export with { PersonalDataExportConfirmed = true });
            Assert.Equal(preview.PdfBytes.ToArray(), await File.ReadAllBytesAsync(path));
            await Service.SaveAsync(new(Guid.NewGuid(), new(Guid.NewGuid(), 0, "読み上げ", null, null, 4, definition)));
            var stale = await Assert.ThrowsAsync<UseCaseException>(() => Service.VerifyAsync(new(preview)).AsTask());
            Assert.Equal("REPORT_SOURCE_CHANGED", stale.Code);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task HouseholdFiltersIntersectAndRespectTheBuddhaCountOverride()
    {
        await workspace.SignInAsync("editor");
        var district = Guid.NewGuid();
        await using (var db = workspace.Database.OpenContext())
        {
            db.Add(new BasicLookup { Id = district, Kind = LookupKind.District, Code = "E", LabelRaw = "東地区" });
            foreach (var (area, grave, name) in new[]
            {
                ((Guid?)district, GraveStatus.HasGrave, "架空山田家"), (null, GraveStatus.HasGrave, "別の地区"),
                (district, GraveStatus.NoGrave, "墓なし")
            })
                db.Add(new Household { Id = Guid.NewGuid(), DisplayNameRaw = name, DistrictId = area, GraveStatus = grave,
                    MaintenanceFeeYen = 3000, BuddhaCountOverride = 4 });
            await db.SaveChangesAsync();
        }
        var definition = TableTemplates.Default("household-horizontal");
        var rows = await Service.RowsAsync(new(definition with
        {
            Selection = definition.Selection with { DistrictIds = [district], GraveStatusFilter = GraveStatus.HasGrave },
            Layout = definition.Layout with { Slots = [new(TableFieldKind.HouseholdName), new(TableFieldKind.MaintenanceFee),
                new(TableFieldKind.BuddhaCount)] }
        }, 2027));
        var group = Assert.Single(rows.Groups);
        Assert.Equal("東地区", group.Title);
        Assert.Equal(["架空山田家", "3000円", "4"], Assert.Single(group.Rows).Cells);
    }

    [Fact]
    public async Task CopiesCanBeEditedAndDeletedButBuiltInsRetainTheirIdentity()
    {
        await workspace.SignInAsync("editor");
        await using (var db = workspace.Database.OpenContext())
        {
            DatasetDefaults.Seed(db, workspace.AdministratorId, workspace.Clock.GetUtcNow());
            await db.SaveChangesAsync();
        }
        var originals = await Service.ListAsync();
        Assert.Equal(4, originals.Count);
        var original = originals.First();
        var copy = original with { Id = Guid.NewGuid(), Revision = 0, BuiltInKey = null, NameRaw = "架空寺院の表" };
        var created = await Service.SaveAsync(new(Guid.NewGuid(), copy));
        var updated = await Service.SaveAsync(new(Guid.NewGuid(), created with { NameRaw = "掲示用" }));
        Assert.Equal(2, updated.Revision);
        Assert.Equal("掲示用", (await Service.ListAsync()).Single(t => t.Id == created.Id).NameRaw);
        await Assert.ThrowsAsync<UseCaseException>(() => Service.SaveAsync(new(Guid.NewGuid(), created)).AsTask());
        await Assert.ThrowsAsync<UseCaseException>(() => Service.DeleteAsync(new(Guid.NewGuid(), original.Id, original.Revision)).AsTask());
        await Service.DeleteAsync(new(Guid.NewGuid(), created.Id, updated.Revision));
        Assert.DoesNotContain(await Service.ListAsync(), t => t.Id == created.Id);
        await workspace.SignInAsync("viewer");
        var denied = await Assert.ThrowsAsync<UseCaseException>(() => Service.SaveAsync(
            new(Guid.NewGuid(), copy with { Id = Guid.NewGuid() })).AsTask());
        Assert.Equal("ACCESS_DENIED", denied.Code);
    }

    [Fact]
    public void InvalidDefinitionsAreRejectedBeforeQueryOrRender()
    {
        var json = TableTemplates.BuiltIns(workspace.Clock.GetUtcNow()).First().DefinitionJson;
        foreach (var invalid in new[] { "{}", "{", json.Replace("\"ColumnsPerPage\":9", "\"ColumnsPerPage\":0"),
            json.Replace("\"UpperBand\"", "\"LowerBandRight\""), json.Replace("\"Kanji\"", "\"unexpected\""),
            json.Replace("\"DharmaOrSecularName\"", "\"PersonName\""), json + new string(' ', 65_536) })
            Assert.Equal("TABLE_TEMPLATE_INVALID", Assert.Throws<UseCaseException>(() => TableTemplates.Parse(invalid)).Code);
    }

    public void Dispose() => workspace.Dispose();
}
