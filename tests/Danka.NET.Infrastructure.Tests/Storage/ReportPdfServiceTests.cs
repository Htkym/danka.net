using Danka.NET.Application;
using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Genealogy;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Pdf;
using Danka.NET.Infrastructure.Storage;
using Danka.NET.Infrastructure.Tests.Pdf;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using Zendiator;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class ReportPdfServiceTests : IDisposable
{
    private readonly WorkspaceFixture workspace = new();
    private readonly string directory = Directory.CreateDirectory(Path.Combine(GuidePdfRendererTests.CreateArtifactDirectory(), Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public async Task OnlyTheOfficeFamilyTreeReceivesTheHouseholdNumberAndNotes()
    {
        await workspace.SignInAsync("editor");
        var homes = new HouseholdService(workspace.Transactions, workspace.Session, workspace.Clock);
        var home = await homes.RegisterAsync(new(Guid.NewGuid(), Guid.NewGuid(),
            new("架空山田家", NoteRaw: "世帯のみの覚書", HouseholdCode: "ABC-123"),
            new(new("架空花子", NoteRaw: "個人の備考"), "本人"), []));
        var trees = new GenealogyService(workspace.Transactions, workspace.Session, workspace.Clock);
        var query = new GetFamilyTree(home.HouseholdId);
        var tree = await trees.GetAsync(query);
        var parent = new NewRelative(Guid.NewGuid(), home.HouseholdId, "架空一郎", "いちろう",
            "架空院釋明信", "かくういん", new() { RawText = "明治三年春", BasisNoteRaw = "寺務用の日付根拠" }, "父");
        var sequence = await trees.SaveAsync(new(Guid.NewGuid(), tree.ContentChangeSequence,
            [new(Guid.NewGuid(), 0, new(parent.Id, Assert.Single(tree.Members).Id, KinshipKind.ParentChild, NoteRaw: "続柄の備考"))],
            "続柄を確認", parent));

        var renderer = new FamilyRenderer();
        var reports = new ReportPdfService(workspace.Transactions, workspace.Session, renderer, new OutputFileStore(), workspace.Clock);
        var selection = new ReportSelection.FamilyTree(query, sequence, false);
        var request = new ExportReportPdf(selection, Path.Combine(directory, "family.pdf"), true);
        var stale = request with { Selection = selection with { ContentSequence = tree.ContentChangeSequence } };
        Assert.Equal("REPORT_SOURCE_CHANGED", (await Assert.ThrowsAsync<UseCaseException>(() => reports.ExportAsync(stale).AsTask())).Code);
        Assert.False(File.Exists(stale.Destination));

        var result = await reports.ExportAsync(request);
        Assert.Equal(("family-tree", 2), (result.TemplateId, result.RowCount));
        Assert.Null(renderer.Last!.Office);
        using var handout = PdfDocument.Open(request.Destination);
        var page = Assert.Single(handout.GetPages());
        Assert.InRange(page.Width, 841, 842);
        Assert.InRange(page.Height, 595, 596);
        Assert.Equal("家系図", handout.Information.Title);
        foreach (var field in new[] { "架空山田家", "架空寺院", "2026年1月1日", "1 頁", "架空花子", "代表者", "故人",
            "架空一郎", "いちろう", "架空院釋明信", "かくういん", "明治三年春", "檀家お渡し用" })
            Assert.Contains(field, page.Text);
        foreach (var field in new[] { "ABC-123", "世帯番号", "世帯のみの覚書", "続柄の備考", "個人の備考", "寺務用の日付根拠" })
            Assert.DoesNotContain(field, page.Text);
        Assert.True(page.Letters.Single(l => l.Value == "郎").BoundingBox.Right < page.Letters.Single(l => l.Value == "釋").BoundingBox.Left);

        var office = request with { Selection = selection with { Office = true }, Destination = Path.Combine(directory, "office.pdf") };
        await reports.ExportAsync(office);
        using var copy = PdfDocument.Open(office.Destination);
        var text = string.Concat(copy.GetPages().Select(p => p.Text));
        foreach (var field in new[] { "寺務控え", "世帯番号", "ABC-123", "世帯のみの覚書", "続柄の備考" })
            Assert.Contains(field, text);
        Assert.DoesNotContain("個人の備考", text);
        Assert.DoesNotContain("寺務用の日付根拠", text);

        await workspace.SignInAsync("viewer");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => reports.ExportAsync(office).AsTask())).Code);
    }

    private sealed class FamilyRenderer : IReportPdfRenderer
    {
        public FamilyTreePdf? Last { get; private set; }
        public byte[] Render(ReportPdf report, CancellationToken cancellationToken = default)
        {
            Last = Assert.IsType<FamilyTreePdf>(report);
            return new ReportPdfRenderer().Render(report, cancellationToken);
        }
    }

    [Fact, Trait("Acceptance", "T-MEM-10")]
    public async Task ConfirmedDayRulesBindOnePageToBothTheDeathAndTheActiveTempleVersion()
    {
        var (register, _) = await CreateDataAsync();
        await workspace.SignInAsync();
        var service = new MemorialService(workspace.Transactions, workspace.Session, workspace.Clock);
        Assert.Null(await service.GetDayRuleAsync());
        var command = new ConfirmDayRule(Guid.NewGuid(), 0, new(true, 8, 13, true), "寺院の暦を確認");
        var rule = await service.ConfirmDayRuleAsync(command);
        Assert.Equal(rule, await service.ConfirmDayRuleAsync(command));
        Assert.Equal(rule, await service.GetDayRuleAsync());
        var (id, revision) = register.Rows[0];
        var selection = new ReportSelection.DaySchedule(id, revision, rule.Id);
        var path = Path.Combine(directory, "schedule.pdf");
        var export = new ExportReportPdf(selection, path, true);
        var reports = new ReportPdfService(workspace.Transactions, workspace.Session, new ReportPdfRenderer(), new OutputFileStore(), workspace.Clock);
        await workspace.SignInAsync("viewer");
        await Assert.ThrowsAsync<UseCaseException>(() => reports.ExportAsync(export).AsTask());
        await workspace.SignInAsync("editor");
        await Assert.ThrowsAsync<UseCaseException>(() => service.ConfirmDayRuleAsync(command).AsTask());
        await Assert.ThrowsAsync<UseCaseException>(() => reports.ExportAsync(export with
            { Selection = selection with { Revision = revision + 1 } }).AsTask());
        Assert.False(File.Exists(path));
        var saved = await reports.ExportAsync(export);
        Assert.Equal(9, saved.RowCount);
        using var book = PdfDocument.Open(path);
        Assert.Equal(1, book.NumberOfPages);
        var text = book.GetPage(1).Text;
        Assert.Contains("架空故人", text);
        Assert.Contains("かくう", text);
        Assert.Contains("釋光明", text);
        Assert.Contains("しゃくこうみょう", text);
        Assert.Contains("2024年10月18日", text);
        Assert.Contains("2024年11月29日", text);
        Assert.Contains("2025年1月19日", text);
        Assert.Contains("2025年8月13日", text);
        Assert.DoesNotContain("秘密の備考", text);
        await workspace.SignInAsync();
        await service.ConfirmDayRuleAsync(new(Guid.NewGuid(), 1, new(false, 7, 13, false), "起算日を変更"));
        var stale = export with { Destination = Path.Combine(directory, "stale.pdf") };
        var error = await Assert.ThrowsAsync<UseCaseException>(() => reports.ExportAsync(stale).AsTask());
        Assert.Equal("REPORT_SOURCE_CHANGED", error.Code);
        Assert.False(File.Exists(stale.Destination));
        await Assert.ThrowsAsync<UseCaseException>(() => service.ConfirmDayRuleAsync(command with { OperationId = Guid.NewGuid() }).AsTask());
    }

    [Fact]
    public async Task TypedRoutePrintsOnlySelectedRecordsAndAuditsEverySuccessfulExportWithoutInvalidatingTheBatch()
    {
        var (register, memorial) = await CreateDataAsync();
        await workspace.SignInAsync("editor");
        await using var provider = new ServiceCollection().AddDankaApplication().AddDankaLocalWorkspace()
            .AddSingleton<IWorkspaceTransactionFactory>(workspace.Transactions).AddSingleton(workspace.Session)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        await using var scope = provider.CreateAsyncScope();
        var bus = scope.ServiceProvider.GetRequiredService<IZendiator>();
        var path = Path.Combine(directory, "register.pdf");
        var request = new ExportReportPdf(register, path);
        var unconfirmed = await Assert.ThrowsAsync<UseCaseException>(() => bus.SendAsync(request).AsTask());
        Assert.Equal("PERSONAL_DATA_EXPORT_NOT_CONFIRMED", unconfirmed.Code);
        Assert.False(File.Exists(path));
        await bus.SendAsync(request with { PersonalDataExportConfirmed = true });
        using var book = PdfDocument.Open(path);
        Assert.Contains("架空故人", book.GetPage(1).Text);
        Assert.Contains("釋光明", book.GetPage(1).Text);
        Assert.DoesNotContain("対象外", book.GetPage(1).Text);
        Assert.DoesNotContain("秘密の備考", book.GetPage(1).Text);
        var listPath = Path.Combine(directory, "memorial.pdf");
        await bus.SendAsync(new ExportReportPdf(memorial, listPath, true));
        using var list = PdfDocument.Open(listPath);
        Assert.Contains("三回忌", list.GetPage(1).Text);
        Assert.DoesNotContain("対象外", list.GetPage(1).Text);
        var labelPath = Path.Combine(directory, "labels.pdf");
        var result = await bus.SendAsync(new ExportReportPdf(memorial with { AddressLabels = true }, labelPath, true));
        using var labels = PdfDocument.Open(labelPath);
        Assert.Equal(1, result.RowCount);
        Assert.Equal(new FileInfo(labelPath).Length, result.BytesWritten);
        Assert.Contains("架空代表者", Assert.Single(labels.GetPages()).Text);
        Assert.DoesNotContain("架空故人", labels.GetPage(1).Text);
        await using var db = workspace.Database.OpenContext();
        Assert.Equal(memorial.ContentSequence, db.Set<DatasetMetadata>().Single().ContentChangeSequence);
        var audits = db.Set<AuditEvent>().Where(row => row.Action == "ExportPdf").ToArray();
        Assert.Equal(3, audits.Length);
        Assert.All(audits, row =>
        {
            Assert.Equal(workspace.EditorId, row.ActorUserId);
            Assert.DoesNotContain("架空", row.BeforeAfterJson);
            Assert.DoesNotContain(directory, row.BeforeAfterJson);
        });
    }

    [Theory]
    [InlineData("lock")]
    [InlineData("revoke")]
    [InlineData("edit")]
    public async Task LockRevocationOrContentChangeAtPublicationRemovesStagedPdf(string change)
    {
        var (register, _) = await CreateDataAsync();
        var output = new AfterStageStore(async () =>
        {
            if (change == "lock") { workspace.Session.Lock(); return; }
            await using var db = workspace.Database.OpenContext();
            if (change == "revoke") db.Set<AppUser>().Single(user => user.Id == workspace.AdministratorId).SecurityVersion++;
            else db.Set<DatasetMetadata>().Single().ContentChangeSequence++;
            await db.SaveChangesAsync();
        });
        var reports = new ReportPdfService(workspace.Transactions, workspace.Session, new ReportPdfRenderer(), output, workspace.Clock);
        var error = await Record.ExceptionAsync(() => reports.ExportAsync(new(register, Path.Combine(directory, "stale.pdf"), true)).AsTask());
        Assert.True(error is UseCaseException or OperationCanceledException, error?.ToString());
        Assert.Empty(Directory.GetFiles(directory));
        await using var check = workspace.Database.OpenContext();
        Assert.False(await check.Set<AuditEvent>().AnyAsync(value => value.Action == "ExportPdf"));
    }

    [Fact]
    public async Task PreventsStaleUnresolvedAndUnauthorizedMailings()
    {
        var (register, memorial) = await CreateDataAsync();
        var service = new ReportPdfService(workspace.Transactions, workspace.Session, new ReportPdfRenderer(), new OutputFileStore(), workspace.Clock);
        var path = Path.Combine(directory, "labels.pdf");
        var changed = memorial with { ContentSequence = memorial.ContentSequence - 1 };
        Assert.Equal("REPORT_SOURCE_CHANGED", (await Assert.ThrowsAsync<UseCaseException>(() => service.ExportAsync(new(changed, path, true)).AsTask())).Code);
        var unknown = memorial with { Rows = [(register.Rows[0].Id, null)], AddressLabels = true };
        Assert.Equal("MAILING_REVIEW_REQUIRED", (await Assert.ThrowsAsync<UseCaseException>(() => service.ExportAsync(new(unknown, path, true)).AsTask())).Code);
        await workspace.SignInAsync("viewer");
        var denied = await Assert.ThrowsAsync<UseCaseException>(() => service.ExportAsync(new(register, path, true)).AsTask());
        Assert.Equal("ACCESS_DENIED", denied.Code);
        Assert.Empty(Directory.GetFiles(directory));
    }

    private async Task<(ReportSelection.Register, ReportSelection.Memorial)> CreateDataAsync()
    {
        await workspace.SignInAsync();
        var rules = new MemorialService(workspace.Transactions, workspace.Session, workspace.Clock);
        var rule = Guid.NewGuid();
        var item = Guid.NewGuid();
        var draft = await rules.SaveAsync(new(Guid.NewGuid(), rule, 0, "fixture", 1, "架空規則", 2026, 2026, LeapDayPolicy.NeedsReview,
            [new(item, "third", "三回忌", 2, 0, true)]));
        await rules.SetStatusAsync(new(Guid.NewGuid(), rule, draft.Revision, RuleSetStatus.Confirmed, "確認済み"));
        var people = new PersonService(workspace.Transactions, workspace.Session, workspace.Clock);
        var representative = Guid.NewGuid();
        await people.SaveAsync(new(Guid.NewGuid(), representative, 0, new("架空代表者")));
        var home = Guid.NewGuid();
        await new HouseholdService(workspace.Transactions, workspace.Session, workspace.Clock)
            .SaveAsync(new(Guid.NewGuid(), home, 0, new("架空世帯", PostalCodeRaw: "123-4567", AddressRaw: "架空町", RepresentativePersonId: representative)));
        var date = new HistoricalDate
        {
            SourceCalendar = CalendarKind.Gregorian, GregorianBasis = GregorianBasis.ExplicitGregorian, Precision = DatePrecision.FullDate,
            GregorianYear = 2024, Month = 10, Day = 12, VerificationStatus = VerificationStatus.Confirmed
        };
        var service = new DeceasedService(workspace.Transactions, workspace.Session, workspace.Clock);
        var saved = new List<LedgerSaveResult>();
        foreach (var name in new[] { "架空故人", "故人二", "対象外" })
        {
            var person = Guid.NewGuid();
            await people.SaveAsync(new(Guid.NewGuid(), person, 0, new(name)));
            saved.Add(await service.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0,
                new(person, name, date, SecularReadingRaw: "かくう", NoteRaw: "秘密の備考",
                    DharmaNameRaw: "釋光明", DharmaReadingRaw: "しゃくこうみょう"))
            { Households = [new(Guid.NewGuid(), home)] }));
        }
        var batch = await rules.CalculateAsync(2026, rule);
        return (new(false, [(saved[0].Id, saved[0].Revision)]),
            new(rule, 2026, batch.InputContentSequence, [(saved[0].Id, item), (saved[1].Id, item)], false));
    }

    public void Dispose()
    {
        workspace.Dispose();
        Directory.Delete(directory, true);
    }
}
