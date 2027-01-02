using Danka.NET.Application.Storage;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class LivingNameTests : IDisposable
{
    private readonly WorkspaceFixture fixture = new();
    private PersonService People => new(fixture.Transactions, fixture.Session, fixture.Clock);
    private DeceasedService Deaths => new(fixture.Transactions, fixture.Session, fixture.Clock);
    private readonly SavePerson initial = new(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空 光子"))
    {
        LivingName = new(null, new(" 釋\U000E0100　慈光 ", "しゃく じこう", DharmaNameKind.Jugo, new()
        {
            RawText = "昭和五十年頃", GregorianYear = 1975, Precision = DatePrecision.Year, SourceCalendar = CalendarKind.JapaneseEra,
            GregorianBasis = GregorianBasis.HumanConfirmedConversion, VerificationStatus = VerificationStatus.Confirmed,
            VerifiedByUserId = Guid.NewGuid(), VerifiedAtUtc = DateTimeOffset.MinValue, BasisNoteRaw = "授与台帳で確認"
        }, "旧字を保持\r\n授与台帳"))
    };

    [Fact]
    public async Task EditingTheCurrentDharmaNameKeepsItsIdentityUntilExplicitRevision()
    {
        await fixture.SignInAsync();
        var saved = await People.SaveAsync(initial);
        var old = Assert.Single((await People.GetAsync(initial.PersonId))!.DharmaNames);
        var request = new SaveDeceased(Guid.NewGuid(), Guid.NewGuid(), 0, new(initial.PersonId, "架空 光子", new()));
        var result = await Deaths.RegisterDeathAsync(new(request, saved.Revision, []));
        async Task Edit(string name, bool revise = false)
        {
            result = await Deaths.SaveAsync(request with
            {
                OperationId = Guid.NewGuid(), ExpectedRevision = result.Revision, RecordNameHistory = revise,
                Input = request.Input with { DharmaNameRaw = name }
            });
        }
        using (AutoSaveScope.Enter())
        {
            await Edit("釋明");
            await Edit("釋明心");
        }
        var correction = Assert.Single((await Deaths.GetAsync(request.DeceasedId))!.DharmaNames);
        Assert.Equal(old.Id, correction.Id);
        Assert.Equal(old.Input.NoteRaw, correction.Input.NoteRaw);
        Assert.Equal("釋明心", correction.Input.NameRaw);
        Assert.Single(await Deaths.ListAsync("釋明心"));
        await Edit("釋浄信", revise: true);
        var history = (await Deaths.GetAsync(request.DeceasedId))!.DharmaNames;
        Assert.Equal(2, history.Count);
        Assert.Equal(old.Id, history[0].CorrectionOfId);
        Assert.Equal(correction.Input, history[1].Input);
    }

    [Fact]
    public async Task SearchFindsOnlyTheCurrentNameAndBothLedgersRetainTheOriginals()
    {
        await fixture.SignInAsync();
        var result = await People.SaveAsync(initial);
        Assert.Equal(result, await People.SaveAsync(initial));
        var first = Assert.Single((await People.GetAsync(initial.PersonId))!.DharmaNames);
        Assert.Equal(initial.LivingName!.Input!.NameRaw, first.Input.NameRaw);
        Assert.Equal(fixture.AdministratorId, first.Input.GrantedOn!.VerifiedByUserId);
        Assert.Equal(fixture.Clock.GetUtcNow(), first.Input.GrantedOn.VerifiedAtUtc);
        Assert.Equal("昭和五十年頃", first.Input.GrantedOn.RawText);
        Assert.Equal("旧字を保持\r\n授与台帳", first.Input.NoteRaw);
        var query = new SearchDirectoryHandler(fixture.Transactions, fixture.Session);
        var matches = await query.HandleAsync(new("ｼｬｸｼﾞｺｳ"), default);
        var living = Assert.Single(matches.People);
        Assert.False(living.IsDeceased);
        Assert.Equal(first.Input.NameRaw, living.DharmaNameRaw);
        Assert.Equal(first.Input.ReadingRaw, living.DharmaReadingRaw);
        Assert.Empty(matches.Deceased);
        var edit = initial with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = result.Revision,
            LivingName = new(first.Id, first.Input with { Kind = DharmaNameKind.Gyakushu, NameRaw = "釋明心", ReadingRaw = "しゃくみょうしん" })
        };
        var updated = await People.SaveAsync(edit);
        Assert.Equal(updated, await People.SaveAsync(edit));
        Assert.Empty(await People.ListAsync("慈光"));
        Assert.Equal(initial.PersonId, Assert.Single(await People.ListAsync("釋　明心")).Id);
        var member = (await People.GetAsync(initial.PersonId))!;
        Assert.Equal(2, member.DharmaNames.Count);
        var newest = member.DharmaNames[0];
        Assert.Equal(first.Id, newest.CorrectionOfId);
        Assert.Equal(first with { Status = CurrentRecordStatus.Historical }, member.DharmaNames[1]);
        Assert.Null(newest.ChangeReasonRaw);
        var death = new SaveDeceased(Guid.NewGuid(), Guid.NewGuid(), 0, new(member.Id, member.Input.NameRaw, new() { RawText = "令和元年頃" }));
        var registered = await Deaths.RegisterDeathAsync(new(death, member.Revision, []));
        var record = (await Deaths.GetAsync(death.DeceasedId))!;
        Assert.Equal("釋明心", record.Input.DharmaNameRaw);
        Assert.Equal("しゃくみょうしん", record.Input.DharmaReadingRaw);
        Assert.Equal(member.DharmaNames, record.DharmaNames);
        var after = death with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = registered.Revision, RecordNameHistory = true,
            Input = record.Input with { DharmaNameRaw = "釋浄信", DharmaReadingRaw = "しゃくじょうしん" }
        };
        await Deaths.SaveAsync(after);
        var final = (await People.GetAsync(member.Id))!;
        Assert.True(final.HasDeathRecord);
        var paired = await query.HandleAsync(new("しゃくじょうしん"), default);
        var person = Assert.Single(paired.People);
        Assert.True(person.IsDeceased);
        Assert.Equal("釋浄信", person.DharmaNameRaw);
        Assert.Equal("しゃくじょうしん", person.DharmaReadingRaw);
        Assert.Equal(person.DharmaReadingRaw, Assert.Single(paired.Deceased).DharmaReadingRaw);
        Assert.Equal(3, final.DharmaNames.Count);
        Assert.Equal(newest.Id, final.DharmaNames[0].CorrectionOfId);
        Assert.Equal(DharmaNameKind.Posthumous, final.DharmaNames[0].Input.Kind);
        Assert.Equal(newest.Input, final.DharmaNames[1].Input);
        Assert.Equal(final.DharmaNames, (await Deaths.GetAsync(death.DeceasedId))!.DharmaNames);
        Assert.Equal("DHARMA_DECEASED", (await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(
            edit with { OperationId = Guid.NewGuid(), ExpectedRevision = final.Revision }).AsTask())).Code);
        using var db = fixture.Database.OpenContext();
        Assert.Equal(3, db.Set<AuditEvent>().Count(item => item.EntityType == nameof(DharmaNameRecord) && item.Action == "SaveName"));
    }

    [Fact]
    public async Task StaleAndInvalidEditsRollBackIncludingThePriorVersionAndVoidingIsAdminOnly()
    {
        await fixture.SignInAsync("viewer");
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(initial).AsTask())).Code);
        await fixture.SignInAsync("editor");
        var saved = await People.SaveAsync(initial);
        var name = Assert.Single((await People.GetAsync(initial.PersonId))!.DharmaNames);
        var edit = initial with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = saved.Revision,
            LivingName = new(name.Id, new("訂正後"))
        };
        var stale = edit with { LivingName = new(Guid.NewGuid(), new("競合")) };
        Assert.Equal("CONFLICT", (await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(stale).AsTask())).Code);
        var invalid = edit with { Households = [new(Guid.NewGuid(), Guid.NewGuid())] };
        await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(invalid).AsTask());
        var badDate = edit with { LivingName = new(name.Id, new("改訂", GrantedOn: new() { Month = 14 })) };
        Assert.Equal("DATE_INVALID", (await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(badDate).AsTask())).Code);
        Assert.Equal(name, Assert.Single((await People.GetAsync(initial.PersonId))!.DharmaNames));
        var remove = edit with { LivingName = new(name.Id, null) };
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => People.SaveAsync(remove).AsTask())).Code);
        await fixture.SignInAsync();
        await People.SaveAsync(remove);
        Assert.Empty(await People.ListAsync("慈光"));
        var history = Assert.Single((await People.GetAsync(initial.PersonId))!.DharmaNames);
        Assert.Equal(name with { Status = CurrentRecordStatus.Voided }, history);
    }

    public void Dispose() => fixture.Dispose();
}
