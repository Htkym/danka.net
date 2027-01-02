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
    public void AuditCombinesCalendarDaysAndActorWithExactEntity()
    {
        var first = new AppUserDetails(Guid.NewGuid(), 1, "first", "同姓同名", UserRole.Editor, UserStatus.Active, 1);
        var second = first with { Id = Guid.NewGuid(), LoginName = "second" };
        var users = new[] { first, second }.ToDictionary(user => user.Id);
        var local = new DateTimeOffset(new DateTime(2025, 1, 12, 16, 42, 0, DateTimeKind.Local));
        var entry = new AuditEventDetails(5, local.ToUniversalTime(), ActorKind.User, first.Id, "Person", Guid.NewGuid(),
            "Update", """{"changes":{"before":"旧名","after":"改名"}}""");
        var match = AuditRow.From(entry, users);
        var filter = new AuditFilter(match.Actor, "Person",
            new DateTimeOffset(2025, 1, 12, 0, 0, 0, TimeSpan.FromHours(9)), new DateTimeOffset(2025, 1, 13, 0, 0, 0, TimeSpan.FromHours(9)));
        Assert.Equal(new AuditConditions("", new(2025, 1, 12), new(2025, 1, 13),
            ActorKind.User, first.Id, "Person", ""), filter.Conditions(users.Values));
        Assert.Equal(new AuditChange("記録", "旧名", "改名"), Assert.Single(match.Differences()));
        var fields = match with { Event = entry with { ChangesJson =
            """{"changes":{"before":{"PhoneRaw":"001","NameRaw":"同じ"},"after":{"PhoneRaw":"002","NameRaw":"同じ","AddressRaw":"架空町"}}}""" } };
        Assert.Equal([new("電話番号", "001", "002"), new("住所", "—", "架空町")], fields.Differences());
        var household = match with { Event = entry with { EntityType = "Household", ChangesJson =
            """{"after":{"RepresentativePersonId":"2086bf12-9e45-4978-a728-de2c8b415602","Revision":3,"GraveStatus":1,"MaintenanceFeeYen":5000,"BuddhaCountOverride":0}}""" } };
        Assert.Equal([new("墓の有無", "—", "あり"), new("維持費", "—", "5000"), new("仏数", "—", "0")], household.Differences());
        Assert.Contains("RepresentativePersonId", household.FormatChanges());
        var json = match.FormatChanges();
        Assert.Contains("\n", json);
        Assert.Contains("旧名", json);
        Assert.Contains("改名", json);
    }

    [Fact]
    public void AuditUsesTheRecordedEntityToExplainStatusWithoutRewritingFreeText()
    {
        var entry = new AuditEventDetails(7, DateTimeOffset.UtcNow, ActorKind.User, Guid.NewGuid(),
            "BurialRight", Guid.NewGuid(), "Succession", """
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
        var exported = row with { Event = entry with { EntityType = "DatasetMetadata", Action = "ExportMemorialCsv",
            ChangesJson = """{"changes":{"result":{"CandidateRows":6,"UnresolvedRows":1}}}""" } };
        Assert.Equal([("出力結果・年忌の対象件数", "6"), ("出力結果・計算できない記録の件数", "1")], exported.RecordedValues());
        var unknown = row with { Event = entry with { ChangesJson = """{"after":{"EntryKind":93,"Other":"原文"}}""" } };
        Assert.Equal([new("記録の種別", "—", "93"), new("Other", "—", "原文")], unknown.Differences());
        var user = row with { Event = entry with { EntityType = "AppUser", Action = "Update",
            ChangesJson = """{"before":{"Status":0,"Role":"Editor"},"after":{"Status":1,"Role":"Viewer"}}""" } };
        Assert.Equal([new("状態", "有効", "無効"), new("役割", "入力担当", "閲覧のみ")], user.Differences());
        var transfer = row with { Event = entry with { EntityType = "IntermentRecord", Action = "EndInterment",
            ChangesJson = """{"changes":{"before":0,"after":2}}""" } };
        Assert.Equal(new AuditChange("状態", "現在", "過去の記録"), Assert.Single(transfer.Differences()));
    }

    [Fact]
    public void AccountEditingWithoutResetSendsNoPassword()
    {
        var user = new AppUserDetails(Guid.NewGuid(), 0, "account", "登録者", UserRole.Viewer, UserStatus.Active, 0);
        var registration = new AdminEdit.Account(user).Request(Guid.NewGuid(), "new-password");
        Assert.Equal("new-password", registration.Password);
        var change = new AdminEdit.Account(user with { Revision = 1 }).Request(Guid.NewGuid(), "");
        Assert.Null(change.Password);
    }

    [Fact]
    public void SettingsRoundTripKnownAndCustomDurationsWithoutChangingUnrelatedFields()
    {
        var settings = new ProtectionConfiguration(Guid.NewGuid(), 7, @"C:\test", 180, 54, 11);
        var input = ProtectionEdit.From(settings) with { Directory = "" };
        Assert.Equal("3時間ごと", SettingPreset.For(SettingPreset.Intervals, input.Interval).Label);
        Assert.Same(SettingPreset.Custom, SettingPreset.For(SettingPreset.Retentions, input.Retained));
        var request = input.Request(Guid.NewGuid());
        Assert.Null(request.BackupDirectory);
        Assert.Equal(settings.AutoLockMinutes, request.AutoLockMinutes);
        Assert.Equal(settings.RetainedBackupCount, request.RetainedBackupCount);
        Assert.Equal(settings.BackupIntervalMinutes, request.BackupIntervalMinutes);
        Assert.Equal(settings.Revision, request.ExpectedRevision);
        var updated = (input with { Interval = "１４４０", Retained = "１００" }).Request(Guid.NewGuid());
        Assert.Equal(1440, updated.BackupIntervalMinutes);
        Assert.Equal(100, updated.RetainedBackupCount);
        Assert.Throws<UseCaseException>(() => (input with { Interval = "1441" }).Request(Guid.NewGuid()));
        Assert.Throws<UseCaseException>(() => (input with { Retained = "3.5" }).Request(Guid.NewGuid()));

        var original = new AdminEdit.Temple("架空寺", 4, "30");
        Assert.Equal("30分（おすすめ）", SettingPreset.For(SettingPreset.LockTimes, original.Idle).Label);
        Assert.Null((original with { Name = "架空寺院" }).Request(Guid.NewGuid(), original).AutoLockMinutes);
        Assert.Equal(11, (original with { Idle = "１１" }).Request(Guid.NewGuid(), original).AutoLockMinutes);
        Assert.Throws<UseCaseException>(() => (original with { Idle = "0" }).Request(Guid.NewGuid(), original));
    }

    [Fact]
    public void MaintenanceMessagesDistinguishSuccessfulBackupWithRetentionWarningFromFailure()
    {
        Assert.Empty(DankaUI.FriendlyMaintenanceError(null));
        foreach (var code in new[] { "BACKUP_RETENTION_FAILED", "BACKUP_RETENTION_CANCELLED", "BACKUP_RETENTION_INVALID" })
            Assert.Contains("作成済み", DankaUI.FriendlyMaintenanceError(code));
        foreach (var code in new[] { "BACKUP_DESTINATION_UNAVAILABLE", "ARCHIVE_WRITE_FAILED", "AUTO_BACKUP_FAILED",
            "MAINTENANCE_INTERRUPTED", "MAINTENANCE_CANCELLED", "BACKUP_SETTINGS_CHANGED", "UNKNOWN_ERROR" })
        {
            var message = DankaUI.FriendlyMaintenanceError(code);
            Assert.Contains("確認", message);
            Assert.DoesNotContain(code, message);
            Assert.DoesNotContain("作成済み", message);
        }
    }
}
