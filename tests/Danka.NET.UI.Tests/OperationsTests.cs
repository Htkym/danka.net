using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Settings;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;
using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class OperationsTests
{
    [Fact]
    public void AuditCombinesLocalTimeAndActorWithExactEntityAndAction()
    {
        var first = new AppUserDetails(Guid.NewGuid(), 1, "first", "同姓同名", UserRole.Editor, UserStatus.Active, 1);
        var second = first with { Id = Guid.NewGuid(), LoginName = "second" };
        var users = new[] { first, second }.ToDictionary(user => user.Id);
        var local = new DateTimeOffset(new DateTime(2025, 1, 12, 16, 42, 0, DateTimeKind.Local));
        var entry = new AuditEventDetails(5, local.ToUniversalTime(), ActorKind.User, first.Id, "Person", Guid.NewGuid(),
            "Update", "訂正", """{"changes":{"before":"旧名","after":"改名"}}""");
        var rows = new[]
        {
            entry,
            entry with { Sequence = 4, ActorUserId = second.Id },
            entry with { Sequence = 3, OccurredAtUtc = local.AddHours(-1) },
            entry with { Sequence = 2, EntityType = "PersonSearchAlias" },
            entry with { Sequence = 1, Action = "UpdateStatus" }
        }.Select(item => AuditRow.From(item, users)).ToArray();

        var filter = new AuditFilter("２０２５-０１-１２ １６", rows[0].Actor, "Person", "Update");
        var match = Assert.Single(filter.Apply(rows));
        Assert.Equal(entry, match.Event);
        var json = match.FormatChanges();
        Assert.Contains("\n", json);
        Assert.Contains("旧名", json);
        Assert.Contains("改名", json);
    }

    [Fact]
    public void AccountRegistrationHasAnAuditReasonAndEditingWithoutResetSendsNoPassword()
    {
        var user = new AppUserDetails(Guid.NewGuid(), 0, "account", "登録者", UserRole.Viewer, UserStatus.Active, 0);
        var registration = new AdminEdit.Account(user).Request(Guid.NewGuid(), "new-password", "");
        Assert.False(string.IsNullOrWhiteSpace(registration.Reason));
        Assert.Equal("new-password", registration.Password);
        var change = new AdminEdit.Account(user with { Revision = 1 }).Request(Guid.NewGuid(), "", "表示名の訂正");
        Assert.Null(change.Password);
        Assert.Equal("表示名の訂正", change.Reason);
    }

    [Fact]
    public void InvalidSortOrderIsNeverSavedAsZero()
    {
        var lookup = new LookupOption(Guid.NewGuid(), 0, LookupKind.District, "A", "地区A", 0, true);
        var input = new AdminEdit.Lookup(lookup, "2.5");
        Assert.Throws<UseCaseException>(() => input.Request(Guid.NewGuid(), ""));
        var request = (input with { Order = "3" }).Request(Guid.NewGuid(), "");
        Assert.Equal(3, request.SortOrder);
        Assert.False(string.IsNullOrWhiteSpace(request.Reason));
    }

    [Fact]
    public void DisablingAutomaticBackupKeepsTheAutoLockAndRetentionSettings()
    {
        var settings = new ProtectionConfiguration(Guid.NewGuid(), 7, @"C:\test", 120, 54, 11);
        var input = ProtectionEdit.From(settings) with { Directory = "" };
        var request = input.Request(Guid.NewGuid(), "保存先を移行");
        Assert.Null(request.BackupDirectory);
        Assert.Equal(settings.AutoLockMinutes, request.AutoLockMinutes);
        Assert.Equal(settings.RetainedBackupCount, request.RetainedBackupCount);
        Assert.Equal(settings.BackupIntervalMinutes, request.BackupIntervalMinutes);
        Assert.Equal(settings.Revision, request.ExpectedRevision);
        Assert.Throws<UseCaseException>(() => (input with { Idle = "0" }).Request(Guid.NewGuid(), "自動ロックを無効にする"));
        Assert.Throws<UseCaseException>(() => (input with { Retained = "3.5" }).Request(Guid.NewGuid(), "件数変更"));
    }
}
