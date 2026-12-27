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

        public SaveAppUser Request(Guid operation, string password, string reason) =>
            new(operation, User.Id, User.Revision, User.LoginName, User.DisplayName, User.Role, User.Status,
                password.Length == 0 ? null : password, Registration ?? reason);
    }

    public sealed record Temple(string Name, long Sequence) : AdminEdit;

    public sealed record Lookup(LookupOption Option, string Order) : AdminEdit
    {
        public string Name => Option.Kind == LookupKind.District ? "地区" : "区分";
        public override string? Registration => Option.Revision == 0 ? $"{Name}の新規登録" : null;

        public SaveHouseholdLookup Request(Guid operation, string reason)
        {
            if (!NumericInput.TryParse(Order, out var sortOrder))
                throw new UseCaseException("VALIDATION_FAILED", "表示順は整数で入力してください。");
            return new(operation, Option.Id, Option.Revision, Option.Kind, Option.Code, Option.LabelRaw,
                sortOrder, Option.IsActive, Registration ?? reason);
        }
    }
}

internal sealed record AdminSubmission(AdminEdit Edit, string Reason, bool HasPassword);

internal sealed record ProtectionEdit(long Revision, string Directory, string Interval, string Retained, string Idle)
{
    public static ProtectionEdit From(ProtectionConfiguration config) => new(config.Revision,
        config.BackupDirectory ?? "", config.BackupIntervalMinutes.ToString(),
        config.RetainedBackupCount.ToString(), config.AutoLockMinutes.ToString());

    public SaveProtectionConfiguration Request(Guid operation, string reason)
    {
        if (!NumericInput.TryParse(Interval, out var interval) || interval is < 1 or > 1440)
            throw new UseCaseException("VALIDATION_FAILED", "実行間隔は1分から1,440分までの整数で入力してください。");
        if (!NumericInput.TryParse(Retained, out var retained) || retained is < 1 or > 1000)
            throw new UseCaseException("VALIDATION_FAILED", "保持件数は1件から1,000件までの整数で入力してください。");
        if (!NumericInput.TryParse(Idle, out var idle) || idle is < 1 or > 1440)
            throw new UseCaseException("VALIDATION_FAILED", "自動ロック時間は1分から1,440分までの整数で入力してください。");
        return new(operation, Revision, Directory.Length == 0 ? null : Directory, interval, retained, idle, reason);
    }
}
