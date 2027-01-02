using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Dates;

namespace Danka.NET.Infrastructure.Tests.Storage;

public sealed class DeceasedListTests
{
    [Fact]
    public async Task ActiveListPreservesTextAndTieOrderAndRereadsChangedNamesLinksAndDeletions()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.SignInAsync();
        var people = new PersonService(fixture.Transactions, fixture.Session);
        var households = new HouseholdService(fixture.Transactions, fixture.Session);
        var service = new DeceasedService(fixture.Transactions, fixture.Session);
        var first = Guid.Parse("00112233-0000-0000-0000-000000000001");
        var second = Guid.Parse("00112233-0000-0000-0000-000000000002");
        var extra = Guid.NewGuid();
        const string raw = " 髙橋　𠮷辻\U000E0100 ";
        var home = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空世帯"));
        var other = new SaveHousehold(Guid.NewGuid(), Guid.NewGuid(), 0, new("別の架空世帯"));
        await households.SaveAsync(home);
        await households.SaveAsync(other);
        var links = new[] { new HouseholdRelationInput(Guid.NewGuid(), home.HouseholdId), new HouseholdRelationInput(Guid.NewGuid(), other.HouseholdId) };
        var date = new HistoricalDate
        {
            RawText = "２０２２年", GregorianYear = 2022, SourceCalendar = CalendarKind.Gregorian,
            Precision = DatePrecision.Year, GregorianBasis = GregorianBasis.ExplicitGregorian, VerificationStatus = VerificationStatus.Confirmed
        };
        Assert.Empty(await service.ListAsync());
        var later = new SaveDeceased(Guid.NewGuid(), second, 0, new(await Person(), "高橋 𠮷辻\U000E0100", new()));
        await service.SaveAsync(later);
        var earlier = new SaveDeceased(Guid.NewGuid(), first, 0, new(await Person(new() { RawText = "昭和十八年" }), raw, date,
            RecordedAgeLabel: "享年", RecordedAgeText: "七十九", DharmaNameRaw: "架空院𠮷号", DharmaReadingRaw: "かくういん",
            NoteRaw: "原本\n照合済み")) { Households = links };
        await service.SaveAsync(earlier);
        await service.SaveAsync(new(Guid.NewGuid(), extra, 0, new(await Person(), "架空", new()
        {
            RawText = "旧暦六月", SourceCalendar = CalendarKind.Lunisolar, VerificationStatus = VerificationStatus.NeedsReview
        }, SecularReadingRaw: "かくう", RecordedAgeText: "")));
        var rows = await service.ListAsync();
        Assert.Equal(await service.ListAsync(take: 100), rows);
        Assert.Equal([extra, first, second], rows.Select(x => x.Id));
        Assert.Equal(["別の架空世帯", "架空世帯"], rows[1].Households.Split('・').Order(StringComparer.Ordinal));
        Assert.Equal(new DeceasedListRow(first, 1, false, raw, null, "架空院𠮷号", "２０２２年", 2022,
            VerificationStatus.Confirmed, "享年", "七十九", 2)
        {
            PersonId = earlier.Input.PersonId, DharmaReadingRaw = "かくういん", BirthDateRaw = "昭和十八年", NoteRaw = "原本\n照合済み"
        }, rows[1] with { Households = "" });
        Assert.Equal("", rows[0].RecordedAgeText);
        Assert.Null(rows[2].RecordedAgeText);
        await service.SaveAsync(earlier with
        {
            OperationId = Guid.NewGuid(), ExpectedRevision = 1, Households = [links[1]],
            Input = earlier.Input with { DharmaNameRaw = "照合後の法名" }
        });
        await service.SetDeletedAsync(new(Guid.NewGuid(), second, 1, true));
        await fixture.SignInAsync("viewer");
        var changed = await service.ListAsync();
        Assert.Equal([extra, first], changed.Select(x => x.Id));
        Assert.Equal(rows[1] with { Revision = 2, HouseholdCount = 1, Households = "別の架空世帯", DharmaNameRaw = "照合後の法名" }, changed[1]);
        Assert.Equal("ACCESS_DENIED", (await Assert.ThrowsAsync<UseCaseException>(() => service.ListAsync(deleted: true).AsTask())).Code);
        fixture.Session.Lock();
        Assert.Equal("AUTH_REQUIRED", (await Assert.ThrowsAsync<UseCaseException>(() => service.ListAsync().AsTask())).Code);

        async Task<Guid> Person(HistoricalDate? birth = null) =>
            (await people.SaveAsync(new(Guid.NewGuid(), Guid.NewGuid(), 0, new("架空人物", BirthDate: birth)))).Id;
    }
}
