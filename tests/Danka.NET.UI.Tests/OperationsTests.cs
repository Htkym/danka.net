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
        var match = AuditRow.From(entry, users);
        var filter = new AuditFilter("２０２５-０１-１２ １６", match.Actor, "Person", "Update", "２０２５/１/１２", "2025-01-13");
        Assert.Equal(new AuditConditions("2025/01/12 16", new(2025, 1, 12), new(2025, 1, 13),
            ActorKind.User, first.Id, "Person", "Update"), filter.Conditions(users.Values));
        Assert.Throws<UseCaseException>(() => (filter with { From = "2025/2/31" }).Conditions(users.Values));
        Assert.Equal(new AuditChange("記録", "旧名", "改名"), Assert.Single(match.Differences()));
        var fields = match with { Event = entry with { ChangesJson =
            """{"changes":{"before":{"PhoneRaw":"001","NameRaw":"同じ"},"after":{"PhoneRaw":"002","NameRaw":"同じ","AddressRaw":"架空町"}}}""" } };
        Assert.Equal([new("電話番号", "001", "002"), new("住所", "—", "架空町")], fields.Differences());
        var json = match.FormatChanges();
        Assert.Contains("\n", json);
        Assert.Contains("旧名", json);
        Assert.Contains("改名", json);
    }

    [Fact]
    public void AuditUsesTheRecordedEntityToExplainStatusWithoutRewritingFreeText()
    {
        var entry = new AuditEventDetails(7, DateTimeOffset.UtcNow, ActorKind.User, Guid.NewGuid(),
            "BurialRight", Guid.NewGuid(), "Succession", "承継", """
            {"changes":{"after":{"EntryKind":2,"Status":2,"ContactNoteRaw":"Active",
             "PredecessorId":"original-id","EndedOn":{"RawText":"明治五年","SourceCalendar":2}}}}
            """);
        var row = new AuditRow(entry, "担当者");
        var changes = row.Differences();
        Assert.Contains(new AuditChange("記録の種別", "—", "承継"), changes);
        Assert.Contains(new AuditChange("状態", "—", "過去の記録"), changes);
        Assert.Contains(new AuditChange("連絡先の備考", "—", "Active"), changes);
        Assert.Contains(new AuditChange("前の記録", "—", "original-id"), changes);
        Assert.Contains(new AuditChange("終了日・原記載", "—", "明治五年"), changes);
        Assert.Contains(new AuditChange("終了日・暦", "—", "旧暦"), changes);
        Assert.Contains("PredecessorId", row.FormatChanges());
        Assert.Equal("墓所使用権", AuditText.Entity(entry.EntityType));
        Assert.Equal("名義承継", AuditText.Action(entry.Action));
        var imported = row with { Event = entry with { EntityType = "CsvImportBatch", Action = "ApproveCsvImport",
            ChangesJson = """{"formatVersion":1,"changes":{"Kind":2,"RowCount":6}}""" } };
        Assert.Equal([("種別", "過去帳"), ("行数", "6")], imported.RecordedValues());
        var unknown = row with { Event = entry with { ChangesJson = """{"after":{"EntryKind":93,"Other":"原文"}}""" } };
        Assert.Equal([new("記録の種別", "—", "93"), new("Other", "—", "原文")], unknown.Differences());
        var user = row with { Event = entry with { EntityType = "AppUser", Action = "Update",
            ChangesJson = """{"before":{"Status":0,"Role":"Editor"},"after":{"Status":1,"Role":"Viewer"}}""" } };
        Assert.Equal([new("状態", "有効", "無効"), new("役割", "入力担当", "閲覧者")], user.Differences());
        var transfer = row with { Event = entry with { EntityType = "IntermentRecord", Action = "EndInterment",
            ChangesJson = """{"changes":{"before":0,"after":2}}""" } };
        Assert.Equal(new AuditChange("状態", "現在", "過去の記録"), Assert.Single(transfer.Differences()));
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
