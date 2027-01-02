using Danka.NET.Application.Common;
using Danka.NET.Application.Security;
using Danka.NET.Application.Settings;
using Danka.NET.Application.Storage;
using Danka.NET.Domain.Records;

namespace Danka.NET.UI.WinUI;

internal abstract record AdminEdit
{
    public virtual string? Registration => null;
    public virtual Permission Access => Permission.ManageSettings;

    public sealed record Account(AppUserDetails User) : AdminEdit
    {
        public override Permission Access => Permission.ManageUsers;
        public override string? Registration => User.Revision == 0 ? "利用者の新規登録" : null;

        public SaveAppUser Request(Guid operation, string password) =>
            new(operation, User.Id, User.Revision, User.LoginName, User.DisplayName, User.Role, User.Status,
                password.Length == 0 ? null : password);
    }

    public sealed record Temple(string Name, long Sequence, string Idle) : AdminEdit
    {
        public SaveTempleName Request(Guid operation, Temple previous)
        {
            DirectorySettingsService.ValidateName(Name);
            var minutes = SettingPreset.Parse(Idle, "自動ロックまでの時間", 1440);
            return new(operation, Sequence, Name, Idle == previous.Idle ? null : minutes);
        }
    }

    public sealed record Lookup(LookupOption Option) : AdminEdit
    {
        public string Name => Option.Kind == LookupKind.District ? "地区" : "区分";
        public override string? Registration => Option.Revision == 0 ? $"{Name}の新規登録" : null;

        public SaveHouseholdLookup Request(Guid operation)
        {
            DirectorySettingsService.ValidateName(Option.LabelRaw);
            return new(operation, Option.Id, Option.Revision, Option.Kind, Option.Code, Option.LabelRaw,
                Option.SortOrder, Option.IsActive);
        }
    }
}

internal sealed record AdminSubmission(AdminEdit Edit, bool HasPassword);

internal sealed record SettingPreset(int Value, string Label)
{
    public static readonly SettingPreset Custom = new(0, "細かく指定");
    public static readonly SettingPreset[] LockTimes =
        [new(15, "15分"), new(30, "30分（おすすめ）"), new(60, "1時間"), new(120, "2時間"), new(480, "長め（8時間）"), Custom];
    public static readonly SettingPreset[] Intervals =
        [new(30, "30分ごと"), new(60, "1時間ごと（おすすめ）"), new(180, "3時間ごと"), new(1440, "1日1回"), Custom];
    public static readonly SettingPreset[] Retentions =
        [new(10, "直近 10 回"), new(30, "直近 30 回（おすすめ）"), new(100, "直近 100 回"), Custom];

    public static SettingPreset For(SettingPreset[] options, string input) =>
        NumericInput.TryParse(input, out var number) ? Array.Find(options, preset => preset.Value == number) ?? Custom : Custom;

    public static int Parse(string input, string name, int max)
    {
        if (!NumericInput.TryParse(input, out var value) || value < 1 || value > max)
            throw new UseCaseException("VALIDATION_FAILED", $"{name}は1から{max:N0}までの整数で入力してください。");
        return value;
    }
}

internal sealed record ProtectionEdit(long Revision, string Directory, string Interval, string Retained, int Idle)
{
    public static ProtectionEdit From(ProtectionConfiguration config) => new(config.Revision,
        config.BackupDirectory ?? "", config.BackupIntervalMinutes.ToString(),
        config.RetainedBackupCount.ToString(), config.AutoLockMinutes);

    public SaveProtectionConfiguration Request(Guid operation) => new(operation, Revision,
        Directory.Length == 0 ? null : Directory,
        SettingPreset.Parse(Interval, "実行する間隔（分）", 1440),
        SettingPreset.Parse(Retained, "残しておく回数", 1000), Idle);
}

internal static partial class DankaUI
{
    public static string FriendlyMaintenanceError(string? code) => code switch
    {
        null or "" => "",
        "BACKUP_RETENTION_FAILED" or "BACKUP_RETENTION_CANCELLED" or "BACKUP_RETENTION_INVALID"
            => "控えは作成済みです。古い控えを整理できませんでした。保存先の空き容量と書き込み権限を確認してください。",
        "MAINTENANCE_INTERRUPTED" or "MAINTENANCE_CANCELLED" or "WORKSPACE_RESTORE_INTERRUPTED"
            => "処理が中断されました。保存先を確認してもう一度お試しください。",
        "BACKUP_DESTINATION_UNAVAILABLE" or "ARCHIVE_PATH_INVALID"
            => "保存先に接続できません。ドライブの接続と保存先のフォルダーを確認してください。",
        "BACKUP_SETTINGS_CHANGED" => "バックアップの設定が変更されました。保存先を確認してもう一度お試しください。",
        "ARCHIVE_WRITE_FAILED" or "AUTO_BACKUP_FAILED"
            => "控えを保存できませんでした。保存先の空き容量と書き込み権限を確認してください。",
        "WORKSPACE_RESTORE_FAILED" => "復旧できませんでした。控えと回復コード、復旧先を確認してください。",
        _ => "処理を完了できませんでした。保存先を確認してもう一度お試しください。"
    };
}
