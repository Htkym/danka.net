using Danka.NET.Application;
using Danka.NET.Application.Burial;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Domain.Records;
using Microsoft.Extensions.DependencyInjection;
using Zendiator;

namespace Danka.NET.Tests;

public sealed class InputValidationTests
{
    [Fact]
    public void InvalidUtf16AndOverlongTextAreRejectedBeforeSerialization()
    {
        var malformed = Assert.Throws<UseCaseException>(() => PersonService.ValidateInput(new("架空\ud800")));
        Assert.Equal("VALIDATION_FAILED", malformed.Code);
        Assert.Equal("氏名に保存できない文字が含まれています。", malformed.Message);
        var longCode = Assert.Throws<UseCaseException>(() => HouseholdService.ValidateInput(new("架空家", HouseholdCode: new string('あ', 129))));
        Assert.Equal("世帯番号の入力と文字数を確認してください。", longCode.Message);
        var reason = Assert.Throws<UseCaseException>(() => InputValidation.Text("　", "訂正理由", 2048, true));
        Assert.Equal("訂正理由の入力と文字数を確認してください。", reason.Message);
    }

    [Fact]
    public void SearchChecksTextBeforeTheRangeAndKeepsEachServiceError()
    {
        var malformed = Assert.Throws<UseCaseException>(() => InputValidation.Search("\ud800", 0, 0, LedgerRelations.Invalid));
        Assert.Equal("検索語に保存できない文字が含まれています。", malformed.Message);
        Assert.Equal("VALIDATION_FAILED", Assert.Throws<UseCaseException>(() => InputValidation.Search("名", 101)).Code);
        Assert.Equal("REFERENCE_INVALID", Assert.Throws<UseCaseException>(() => InputValidation.Search("名", 0, 0, LedgerRelations.Invalid)).Code);
        Assert.Equal("名", InputValidation.Search("　名　", 100));
    }

    [Fact]
    public void BurialSeriesRejectsIntegerOverflowWithoutExcludingTheLastNumber()
    {
        var series = new BurialSeries("東", int.MaxValue, 4, 2);
        Assert.Equal("BURIAL_SERIES_INVALID", Assert.Throws<UseCaseException>(() => series.Codes()).Code);
        Assert.Equal("東2147483647", Assert.Single((series with { Count = 1 }).Codes()));
    }

    [Fact]
    public async Task DispatchReturnsSafeApplicationErrorsBeforeResolvingTheAdminHandler()
    {
        using var provider = new ServiceCollection().AddDankaApplication().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IZendiator>();
        var request = new GetAuditEvents(Conditions: new(From: new(2026, 12, 1), To: new(2026, 11, 30)));
        var date = await Assert.ThrowsAsync<UseCaseException>(() => bus.SendAsync(request).AsTask());
        Assert.Equal("DATE_INVALID", date.Code);
        Assert.Equal("開始日は終了日以前の日付を指定してください。", date.Message);
        var user = new SaveAppUser(Guid.NewGuid(), Guid.NewGuid(), 0, "test", "架空利用者", UserRole.Editor, UserStatus.Active, null, "新規");
        var password = await Assert.ThrowsAsync<UseCaseException>(() => bus.SendAsync(user).AsTask());
        Assert.Equal("PASSWORD_POLICY", password.Code);
        Assert.Equal("新しい利用者にはパスワードを指定してください。", password.Message);
    }
}
