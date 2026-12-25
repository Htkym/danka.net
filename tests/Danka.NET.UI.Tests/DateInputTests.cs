using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Dates;
using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class DateInputTests
{
    private readonly Guid actor = Guid.NewGuid();

    [Theory]
    [InlineData(" ２０２５年 ", 2025, null, null, DatePrecision.Year)]
    [InlineData("2025/01", 2025, 1, null, DatePrecision.YearMonth)]
    [InlineData("2025年1月15日", 2025, 1, 15, DatePrecision.FullDate)]
    [InlineData("2025/01/15", 2025, 1, 15, DatePrecision.FullDate)]
    [InlineData("2000-02-29", 2000, 2, 29, DatePrecision.FullDate)]
    public void GregorianKeepsExactRawTextAndKnownComponents(string raw, int year, int? month, int? day, DatePrecision precision)
    {
        var date = DateInput.Parse(raw).ToDate(actor)!;
        Assert.Equal(raw, date.RawText);
        Assert.Equal(year, date.GregorianYear);
        Assert.Equal(month, date.Month);
        Assert.Equal(day, date.Day);
        Assert.Equal(precision, date.Precision);
        Assert.Equal(VerificationStatus.Unverified, date.VerificationStatus);
        Assert.Null(date.VerifiedByUserId);
    }

    [Theory]
    [InlineData("令和7年1月15日", 2025, 1, 15)]
    [InlineData("昭和60年3月", 1985, 3, null)]
    [InlineData("明治35年", 1902, null, null)]
    [InlineData("平成元年1月8日", 1989, 1, 8)]
    [InlineData("令和元年5月", 2019, 5, null)]
    public void EraConversionRequiresEvidenceAndHumanConfirmation(string raw, int year, int? month, int? day)
    {
        var draft = DateInput.Parse(raw);
        Assert.Null(draft.ToDate(actor)!.GregorianYear);
        var suggested = Assert.IsType<DateInput>(draft.Proposal);
        Assert.Throws<UseCaseException>(() => suggested.ToDate(actor));
        var reviewed = suggested with { Verification = VerificationStatus.Confirmed, VerifiedAt = DateTimeOffset.UtcNow };
        Assert.Throws<UseCaseException>(() => reviewed.ToDate(actor));
        var confirmed = (reviewed with { Note = "原本と照合" }).ToDate(actor)!;
        Assert.Equal(actor, confirmed.VerifiedByUserId);
        Assert.Equal(year, confirmed.GregorianYear);
        Assert.Equal(month, confirmed.Month);
        Assert.Equal(day, confirmed.Day);
        Assert.Equal(confirmed, DateInput.From(confirmed).ToDate(Guid.NewGuid()));
    }

    [Theory]
    [InlineData("寛政12年")]
    [InlineData("明治5年12月2日")]
    [InlineData("昭和64年1月8日")]
    [InlineData("平成元年1月7日")]
    [InlineData("令和元年4月")]
    [InlineData("1900/02/29")]
    [InlineData("2023/13/01")]
    [InlineData("2025年春頃")]
    public void AmbiguousOrInvalidRecordsRemainUnresolved(string raw)
    {
        var draft = DateInput.Parse(raw);
        Assert.Null(draft.Proposal);
        Assert.Contains("要照合", draft.Preview);
        var saved = draft.ToDate(actor)!;
        Assert.Equal(raw, saved.RawText);
        Assert.Equal(DatePrecision.Unknown, saved.Precision);
        Assert.Null(saved.GregorianYear);
        Assert.Null(saved.Month);
        Assert.Null(saved.Day);
    }

    [Fact]
    public void EditingConfirmedDateRequiresReviewWithoutReassigningItsOriginalVerifier()
    {
        var source = ConfirmedDate("2024/02/29");
        var edit = (DateInput.From(source) with { Day = "28" }).Revise().ToDate(Guid.NewGuid())!;
        Assert.Equal(VerificationStatus.NeedsReview, edit.VerificationStatus);
        Assert.Null(edit.VerifiedByUserId);
        Assert.Null(edit.VerifiedAtUtc);
        Assert.Throws<UseCaseException>(() => (DateInput.From(source) with { Year = "2025" }).Revise().ToDate(actor));
    }

    [Fact, Trait("Acceptance", "T-LED-09")]
    public void ReferenceAgeNeverReplacesOriginalAgeAndNeedsConfirmedFullDates()
    {
        var birth = ConfirmedDate("1950/03/02");
        var record = new DeceasedInput(Guid.NewGuid(), "架空故人", ConfirmedDate("2020/03/01"),
            RecordedAgeLabel: "享年", RecordedAgeText: "八十一");
        var draft = DateInput.From(record.DeathDate);
        Assert.Contains("69歳", draft.ReferenceAge(birth, record.DeathDate));
        Assert.Contains("生年月日が未登録", draft.ReferenceAge(null, record.DeathDate));
        Assert.Equal("享年", record.RecordedAgeLabel);
        Assert.Equal("八十一", record.RecordedAgeText);
        var changed = (draft with { Day = "2" }).Revise().ReferenceAge(birth, record.DeathDate);
        Assert.Contains("没年月日を編集中", changed);
        Assert.DoesNotContain("70歳", changed);
        var partial = ConfirmedDate("2020/03");
        Assert.Contains("没年月日が不完全", DateInput.From(partial).ReferenceAge(birth, partial));
        var reversed = ConfirmedDate("1949/03/01");
        Assert.Contains("没年月日が生年月日より前", DateInput.From(reversed).ReferenceAge(birth, reversed));
    }

    private HistoricalDate ConfirmedDate(string raw) =>
        (DateInput.Parse(raw) with { Verification = VerificationStatus.Confirmed, VerifiedAt = DateTimeOffset.UtcNow }).ToDate(actor)!;
}
