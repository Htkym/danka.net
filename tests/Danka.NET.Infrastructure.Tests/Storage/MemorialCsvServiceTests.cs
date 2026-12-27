using System.Text;
using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Memorial;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Memorial;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class MemorialCsvServiceTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private readonly string directory = Path.Combine(Path.GetTempPath(), "Danka.NET.MemorialCsvTests", Guid.NewGuid().ToString("N"));

    [Fact, Trait("Acceptance", "T-MEM-03"), Trait("Acceptance", "T-MEM-04"), Trait("Acceptance", "T-MEM-09")]
    public async Task ConfirmedRuleExportsCandidatesAndUnresolvedRecordsWithSafeCsv()
    {
        var ruleId = await CreateFixtureAsync();
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "年忌.csv");
        var batch = await new MemorialService(fixture.Transactions, fixture.Session, fixture.Clock).CalculateAsync(2026, ruleId);
        var result = await new MemorialCsvService(fixture.Transactions, fixture.Session, new OutputFileStore(), fixture.Clock)
            .ExportAsync(new(ruleId, 2026, batch.InputContentSequence, path, PersonalDataExportConfirmed: true));

        var bytes = await File.ReadAllBytesAsync(path);
        var csv = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetString(bytes);
        Assert.Equal(1, result.CandidateRows); Assert.Equal(1, result.UnresolvedRows);
        Assert.Equal(batch.InputContentSequence, result.InputContentSequence); Assert.Equal(bytes.LongLength, result.BytesWritten);
        Assert.True(bytes.AsSpan(0, 3).SequenceEqual("\uFEFF"u8));
        Assert.Contains("\"状態\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"要確認\"", csv, StringComparison.Ordinal); Assert.Contains("\"算定不能\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"'=架空故人\"", csv, StringComparison.Ordinal); Assert.Contains("没年不明", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("RelatedHouseholdIds", csv);
        Assert.DoesNotContain("[", csv);
        using (var db = fixture.Database.OpenContext())
        {
            var audit = Assert.Single(db.Set<AuditEvent>().Where(e => e.Action == "ExportMemorialCsv"));
            Assert.DoesNotContain(path, audit.BeforeAfterJson);
            Assert.DoesNotContain("架空故人", audit.BeforeAfterJson);
        }
        var original = bytes;
        Assert.Equal("OUTPUT_EXISTS", (await Assert.ThrowsAsync<UseCaseException>(() => new MemorialCsvService(fixture.Transactions, fixture.Session, new OutputFileStore(), fixture.Clock)
            .ExportAsync(new(ruleId, 2026, batch.InputContentSequence, path, PersonalDataExportConfirmed: true)).AsTask())).Code);
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task MailMergeUsesOnlyTheSelectedDistrictAndConfirmedSingleRecipient()
    {
        var ruleId = await CreateFixtureAsync();
        var district = new BasicLookup { Id = Guid.NewGuid(), Kind = LookupKind.District, Code = "E", LabelRaw = "東地区" };
        await using (var db = fixture.Database.OpenContext())
        {
            db.Add(district);
            await db.SaveChangesAsync();
        }
        var homes = new HouseholdService(fixture.Transactions, fixture.Session, fixture.Clock);
        var people = new PersonService(fixture.Transactions, fixture.Session, fixture.Clock);
        var register = new DeceasedService(fixture.Transactions, fixture.Session, fixture.Clock);
        foreach (var area in new[] { "東", "西" })
        {
            var id = Guid.NewGuid();
            await homes.RegisterAsync(new(Guid.NewGuid(), id, new("案内" + area, PostalCodeRaw: "１００－０００１",
                AddressRaw: area + "町一丁目", PhoneRaw: "00-1234", DistrictId: area == "東" ? district.Id : null),
                new(new("代表" + area)), []));
            var person = Guid.NewGuid();
            await people.SaveAsync(new(Guid.NewGuid(), person, 0, new("故人" + area)));
            await register.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new(person, "故人" + area, new HistoricalDate
            {
                SourceCalendar = CalendarKind.Gregorian, GregorianYear = 2020, Month = 3, Day = 1, Precision = DatePrecision.FullDate,
                GregorianBasis = GregorianBasis.ExplicitGregorian, VerificationStatus = VerificationStatus.Confirmed,
                VerifiedAtUtc = fixture.Clock.GetUtcNow(), VerifiedByUserId = fixture.AdministratorId
            }, DharmaNameRaw: "架空法名" + area)) { Households = [new(Guid.NewGuid(), id)] });
        }
        var sheet = await new MemorialService(fixture.Transactions, fixture.Session, fixture.Clock).PrepareAsync(2026, ruleId);
        var filter = new MemorialFilter("故人", MemorialReview.Confirmed, district.Id);
        Assert.Equal("故人東", Assert.Single(sheet.Select(filter, true)).Name);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "宛名.csv");
        var export = new MemorialCsvService(fixture.Transactions, fixture.Session, new OutputFileStore(), fixture.Clock);
        var result = await export.ExportAsync(new(ruleId, 2026, sheet.Batch.InputContentSequence, path, true,
            MemorialCsvKind.MailMerge, filter, sheet));
        Assert.Equal(1, result.CandidateRows);
        Assert.Equal(0, result.UnresolvedRows);
        var csv = await File.ReadAllTextAsync(path);
        Assert.Contains("\"代表東\",\"様\",\"１００－０００１\",\"東町一丁目\",\"00-1234\",\"東地区\"", csv);
        Assert.Contains("2020/03/01", csv);
        Assert.DoesNotContain("代表西", csv);
        Assert.DoesNotContain("不詳", csv);
    }

    [Fact, Trait("Acceptance", "T-MEM-08")]
    public async Task ContentChangeAfterStagingRejectsTheExportAndLeavesNoOutput()
    {
        var ruleId = await CreateFixtureAsync();
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "stale.csv");
        var batch = await new MemorialService(fixture.Transactions, fixture.Session, fixture.Clock).CalculateAsync(2026, ruleId);
        var output = new AfterStageStore(async () =>
        {
            await using var db = fixture.Database.OpenContext();
            db.Set<DatasetMetadata>().Single().ContentChangeSequence++;
            await db.SaveChangesAsync();
        });

        var exception = await Record.ExceptionAsync(() => new MemorialCsvService(fixture.Transactions, fixture.Session, output, fixture.Clock)
            .ExportAsync(new(ruleId, 2026, batch.InputContentSequence, path, PersonalDataExportConfirmed: true)).AsTask());
        Assert.IsType<UseCaseException>(exception);
        Assert.Equal("MEMORIAL_SOURCE_CHANGED", ((UseCaseException)exception!).Code);
        Assert.False(File.Exists(path)); Assert.Empty(Directory.GetFiles(directory));
    }

    private async Task<Guid> CreateFixtureAsync()
    {
        await fixture.SignInAsync();
        var ruleId = Guid.NewGuid();
        var rules = new MemorialService(fixture.Transactions, fixture.Session, fixture.Clock);
        var created = await rules.SaveAsync(new(Guid.NewGuid(), ruleId, 0, "fixture", 1, "架空規則", 2020, 2030, LeapDayPolicy.NeedsReview,
            [new(Guid.NewGuid(), "six", "六回忌", 6, 0, true)]));
        await rules.SetStatusAsync(new(Guid.NewGuid(), ruleId, created.Revision, RuleSetStatus.Confirmed, "架空資料を確認"));

        var households = new HouseholdService(fixture.Transactions, fixture.Session, fixture.Clock);
        var firstHousehold = Guid.NewGuid(); var secondHousehold = Guid.NewGuid();
        await households.SaveAsync(new(Guid.NewGuid(), firstHousehold, 0, new("世帯,一")));
        await households.SaveAsync(new(Guid.NewGuid(), secondHousehold, 0, new("世帯\r\n二")));
        var people = new PersonService(fixture.Transactions, fixture.Session, fixture.Clock);
        var deceased = new DeceasedService(fixture.Transactions, fixture.Session, fixture.Clock);
        var candidatePerson = Guid.NewGuid(); var unresolvedPerson = Guid.NewGuid();
        await people.SaveAsync(new(Guid.NewGuid(), candidatePerson, 0, new("候補人物")));
        await people.SaveAsync(new(Guid.NewGuid(), unresolvedPerson, 0, new("要確認人物")));
        await deceased.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new(candidatePerson, "=架空故人", new HistoricalDate
        {
            SourceCalendar = CalendarKind.Gregorian, GregorianYear = 2020, Precision = DatePrecision.Year, GregorianBasis = GregorianBasis.ExplicitGregorian
        }, DharmaNameRaw: "法名\r\n一")) { Households = [new(Guid.NewGuid(), secondHousehold), new(Guid.NewGuid(), firstHousehold)] });
        await deceased.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new(unresolvedPerson, "不詳故人", new HistoricalDate { RawText = "不詳" })));
        return ruleId;
    }

    public void Dispose()
    {
        fixture.Dispose();
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    private sealed class AfterStageStore(Func<Task> action) : IOutputFileStore
    {
        public async ValueTask<IStagedOutputFile> StageAsync(string destination, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
        {
            var file = await new OutputFileStore().StageAsync(destination, bytes, cancellationToken);
            try { await action(); return file; }
            catch { await file.DisposeAsync(); throw; }
        }
    }
}
